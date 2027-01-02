using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;
using MySuccess.Domain.Finance;

namespace MySuccess.Api;

public record ScheduleEdit(Guid Version, BriefSchedule Schedule);
public record BriefAck(string Ticket, string ProviderId);
record Dispatch(string Ticket, string Name, string Channel, string Slot, string? ProviderId = null);

internal static class Briefs
{
    const string Settings = "BriefSettings", Delivery = "BriefDispatch", Key = "BriefKey";
    static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    static T Read<T>(TallyEntry row) => JsonSerializer.Deserialize<T>(row.Payload)!;
    static IQueryable<TallyEntry> Rows(ErpDb db, Guid company) =>
        db.TallyEntries.Where(x=>x.CompanyId==company);
    static TallyEntry Add(ErpDb db, Guid company, string kind, string key)
    {
        var row = new TallyEntry { CompanyId=company, Kind=kind, SourceKey=key, Payload="", Stamp=DateTime.UtcNow };
        db.Add(row);
        return row;
    }

    static bool Valid(BriefSchedule s)
    {
        if (s == null || s.Days is not { Length: >0 and <=7 } || s.Days.Any(x=>x<0 || x>6) ||
            s.Holidays is not {Length: <=366} || s.Recipients is not {Length: <=30} ||
            !new[]{s.Morning,s.Midday,s.Evening}.All(BriefSchedule.ValidTime) ||
            s.Zone is not { Length: >0 and <=80 } || !TimeZoneInfo.TryFindSystemTimeZoneById(s.Zone,out _)) return false;
        var ids = new HashSet<Guid>();
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in s.Recipients)
        {
            if (p == null || p.Id == Guid.Empty || !ids.Add(p.Id) || string.IsNullOrWhiteSpace(p.Name) ||
                p.Name.Length>80 || p.Role is not ("MD" or "Manager" or "Sales" or "Accounts" or "Warehouse") ||
                p.Channel is not ("Email" or "WhatsApp" or "Both") || p.Frequency is not ("Daily" or "Weekly" or "Monthly") ||
                !new[]{p.Morning,p.Midday,p.Evening}.All(x=>x=="Off" || BriefSchedule.ValidTime(x)) ||
                p.Email is not {Length:<=200} || p.Phone is not {Length:<=16}) return false;
            if (p.Channel!="WhatsApp" && (!Regex.IsMatch(p.Email,@"\A[\w.+-]+@[\w.-]+\.\w+\z") ||
                !destinations.Add(p.Email))) return false;
            if (p.Channel!="Email" && (!Regex.IsMatch(p.Phone,@"\A\+[1-9][0-9]{7,14}\z") ||
                !destinations.Add(p.Phone))) return false;
        }
        return true;
    }

    static async Task<(string Text,string? Alert)> Summary(ErpDb db, Guid company, AccountingProfile config,
        BriefSchedule s, BriefRecipient person, DateTime local)
    {
        var rows=Rows(db,company).AsNoTracking();
        var date=DateOnly.FromDateTime(local);
        var zone=TimeZoneInfo.FindSystemTimeZoneById(s.Zone);
        var start=DateTime.SpecifyKind(local.Date,DateTimeKind.Unspecified);
        while(zone.IsInvalidTime(start)) start=start.AddMinutes(1);
        var utc=TimeZoneInfo.ConvertTimeToUtc(start,zone);
        string Stamp(DateTime at)=>TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at,DateTimeKind.Utc),zone).ToString("dd MMM HH:mm");
        var name=(await DocumentSettings.Get(db,company,config)).Name;
        var parts=new List<string>{ $"{(string.IsNullOrWhiteSpace(name)?"ERP":name)} | {local:dd MMM yyyy HH:mm} {s.Zone}" };
        var role=person.Role;
        string? alert=null;
        if(role is "MD" or "Manager" or "Sales")
        {
            var enquiries=db.Enquiries.Where(x=>x.CompanyId==company);
            var quotes=db.QuoteRevisions.Where(x=>x.CompanyId==company);
            var pending=await quotes.CountAsync(x=>x.Approved==null && !db.QuoteRevisions.Any(y=>
                y.CompanyId==company && y.EnquiryId==x.EnquiryId && y.Revision>x.Revision));
            parts.Add($"Enquiries today {await enquiries.CountAsync(x=>x.ReceivedAtUtc>=utc)}, open {await enquiries.CountAsync(x=>x.Status==EnquiryStatus.Open)}");
            parts.Add($"Quotes approved today {await quotes.CountAsync(x=>x.Approved==true && x.ReviewedUtc>=utc)}, pending review {pending}");
            var orders=db.TallyEntries.Where(x=>x.CompanyId==company && x.Kind=="CustomerPO");
            parts.Add($"Sales orders pending {await orders.CountAsync(x=>x.Accepted=="Pending")}, approved {await orders.CountAsync(x=>x.Accepted=="Approved")}");
            if(pending>0) parts.Add("Next step - review pending quotations.");
        }
        if(role is "MD" or "Manager" or "Warehouse")
        {
            var cursor=await rows.SingleOrDefaultAsync(x=>x.Kind=="MasterCursor");
            if(cursor==null || cursor.Accepted!=config.Provider || config.GetValue<Guid>("CompanyId")!=company)
                parts.Add("Stock snapshot unavailable");
            else
            {
                var products=(await rows.Where(x=>x.Kind=="Product").ToListAsync()).Select(Read<TallyRow>).ToArray();
                var negative=products.Count(x=>!x.BalanceMissing && x.Quantity<0);
                var zero=products.Count(x=>!x.BalanceMissing && x.Quantity==0);
                var unknown=products.Count(x=>x.BalanceMissing || x.Quantity==null);
                parts.Add($"Saved stock {Stamp(cursor.Stamp)} - negative {negative}, zero {zero}, unknown {unknown}");
                if(negative>0) alert=$"{parts[0]} | Check {negative} negative stock balances before dispatch. Saved stock {Stamp(cursor.Stamp)}";
            }
        }
        if(role is "MD" or "Accounts")
        {
            var period=config["Tally:From"]+"_"+config["Tally:To"];
            var source=await rows.AnyAsync(x=>x.Kind=="FinanceCursor" && x.SourceKey==period && x.Accepted==config.Provider);
            var saved=source && config.GetValue<Guid>("CompanyId")==company && config.GetValue<bool>("Tally:Finance")
                ? await rows.SingleOrDefaultAsync(x=>x.Kind=="FinanceBook" && x.SourceKey==period &&
                    x.Accepted==config["Tally:Company"]) : null;
            var book=saved==null?null:Read<FinanceBook>(saved);
            if(book==null || date<book.From || date>book.To) parts.Add("No finance snapshot for today");
            else
            {
                var tx=Reconcile.Check(book).Transactions.Where(x=>x.Status=="Balanced" && x.Voucher.Date==date).ToArray();
                var sales=tx.Where(x=>x.Voucher.VoucherType=="Sales").Sum(x=>x.Value);
                parts.Add($"Saved finance {Stamp(saved!.Stamp)} - sales vouchers today INR {sales:N2}, receipts {tx.Count(x=>x.Voucher.VoucherType=="Receipt")}");
            }
        }
        return (string.Join(" | ",parts),alert);
    }

    internal static void MapBriefs(this WebApplication app)
    {
        var admin=app.MapGroup("/api/briefs").RequireAuthorization(p=>p.RequireRole(Roles.Admin));
        admin.MapGet("",async (ClaimsPrincipal user,ErpDb db)=>{
            var rows=Rows(db,user.CompanyId()).AsNoTracking();
            var row=await rows.SingleOrDefaultAsync(x=>x.Kind==Settings);
            var edit=row==null?new ScheduleEdit(Guid.Empty,BriefSchedule.Default):Read<ScheduleEdit>(row);
            var history=await rows.Where(x=>x.Kind==Delivery).OrderByDescending(x=>x.Id).Take(30).ToListAsync();
            var key=await rows.SingleOrDefaultAsync(x=>x.Kind==Key);
            return new {edit.Version,edit.Schedule,expires=key==null?(DateTime?)null:DateTime.SpecifyKind(key.Stamp,DateTimeKind.Utc).AddDays(30),
                history=history.Select(x=>{var d=Read<Dispatch>(x);return new{x.Id,x.Stamp,d.Name,d.Channel,d.Slot,d.ProviderId};})};
        });
        admin.MapPut("",(ScheduleEdit edit,ClaimsPrincipal user,ErpDb db)=>TallyPilotRoutes.Atomic(db,async ()=>{
            if(!Valid(edit.Schedule))return Results.BadRequest(new{error="Check working days, time zone, unique emails and international WhatsApp numbers."});
            var company=user.CompanyId();
            var row=await Rows(db,company).SingleOrDefaultAsync(x=>x.Kind==Settings);
            if((row==null?Guid.Empty:Read<ScheduleEdit>(row).Version)!=edit.Version)
                return Results.Conflict(new{error="Settings changed. Reload before saving."});
            row??=Add(db,company,Settings,"schedule");
            row.Payload=JsonSerializer.Serialize(edit with {Version=Guid.NewGuid()});
            row.Stamp=DateTime.UtcNow;
            row.Accepted=user.FindFirstValue(ClaimTypes.NameIdentifier);
            return Results.NoContent();
        }));
        admin.MapPost("/preview",async Task<IResult>(ScheduleEdit edit,ErpDb db,ClaimsPrincipal user,AccountingProfile config)=>{
            if(!Valid(edit.Schedule))return Results.BadRequest(new{error="Check recipients and schedule before previewing."});
            var s=edit.Schedule;
            var now=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById(s.Zone));
            var previews=new Dictionary<string,string>();
            foreach(var person in s.Recipients.DistinctBy(x=>x.Role))
                previews[person.Role]=(await Summary(db,user.CompanyId(),config,s,person,now)).Text;
            return Results.Ok(previews);
        });
        admin.MapPost("/key",(ErpDb db,ClaimsPrincipal user)=>TallyPilotRoutes.Atomic(db,async ()=>{
            var company=user.CompanyId();
            var row=await Rows(db,company).SingleOrDefaultAsync(x=>x.Kind==Key)??Add(db,company,Key,"n8n");
            var secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            row.Payload=Digest(secret);
            row.Stamp=DateTime.UtcNow;
            row.Accepted=user.FindFirstValue(ClaimTypes.NameIdentifier);
            return Results.Ok(new{key=secret});
        }));

        var jobs=app.MapGroup("/api/automation/v1/briefs").RequireRateLimiting("mail");
        jobs.MapPost("/claim",(HttpRequest req,ErpDb db,AccountingProfile config)=>TallyPilotRoutes.Atomic(db,async ()=>{
            if(await Resolve(req,db) is not Guid company)return Results.Unauthorized();
            config.SelectCompany(company);
            var rows=Rows(db,company);
            var row=await rows.SingleOrDefaultAsync(x=>x.Kind==Settings);
            var work=new List<object>();
            if(row==null || !Read<ScheduleEdit>(row).Schedule.Enabled)return Results.Ok(new{work});
            var s=Read<ScheduleEdit>(row).Schedule;
            var local=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById(s.Zone));
            var cache=new Dictionary<string,(string Text,string? Alert)>();
            foreach(var p in s.Recipients.Where(x=>x.Enabled))
            {
                var slots=s.Due(p,local).ToList();
                if(p.Critical && p.Role is ("Warehouse" or "Manager" or "MD"))slots.Add("Critical");
                if(slots.Count==0)continue;
                foreach(var slot in slots)
                foreach(var channel in p.Channel=="Both"?new[]{"Email","WhatsApp"}:new[]{p.Channel})
                {
                    var address=channel=="Email"?p.Email:p.Phone;
                    var key=Digest($"{local:yyyyMMdd}|{slot}|{channel}|{address.ToLowerInvariant()}");
                    if(await rows.AnyAsync(x=>x.Kind==Delivery && x.SourceKey==key))continue;
                    if(!cache.TryGetValue(p.Role,out var summary))
                        cache[p.Role]=summary=await Summary(db,company,config,s,p,local);
                    var text=slot=="Critical"?summary.Alert:summary.Text;
                    if(text==null)continue;
                    var ticket=Guid.NewGuid().ToString("N");
                    var entry=Add(db,company,Delivery,key);
                    entry.Accepted=ticket;
                    entry.Payload=JsonSerializer.Serialize(new Dispatch(ticket,p.Name,channel,slot));
                    work.Add(new{ticket,channel,address,text=slot+" | "+text});
                }
            }
            return Results.Ok(new{work});
        }));
        jobs.MapPost("/ack",(BriefAck input,HttpRequest req,ErpDb db)=>TallyPilotRoutes.Atomic(db,async ()=>{
            if(await Resolve(req,db) is not Guid company)return Results.Unauthorized();
            if(!Guid.TryParseExact(input.Ticket,"N",out _) || string.IsNullOrWhiteSpace(input.ProviderId) ||
                input.ProviderId.Length>250)return Results.BadRequest();
            var row=await Rows(db,company).SingleOrDefaultAsync(x=>x.Kind==Delivery && x.Accepted==input.Ticket);
            if(row==null)return Results.NotFound();
            var d=Read<Dispatch>(row);
            if(d.ProviderId!=null && d.ProviderId!=input.ProviderId)return Results.Conflict();
            row.Payload=JsonSerializer.Serialize(d with {ProviderId=input.ProviderId});
            return Results.NoContent();
        }));
    }

    static async Task<Guid?> Resolve(HttpRequest req,ErpDb db)
    {
        var secret=req.Headers["X-Brief-Key"].ToString();
        if(secret.Length!=64)return null;
        var hash=Digest(secret);
        var cutoff=DateTime.UtcNow.AddDays(-30);
        var matches=await db.TallyEntries.Where(x=>x.Kind==Key && x.Payload==hash && x.Stamp>cutoff)
            .Select(x=>x.CompanyId).Take(2).ToListAsync();
        return matches.Count==1?matches[0]:null;
    }
}
