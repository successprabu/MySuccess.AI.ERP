using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;
using static MySuccess.Domain.OrderRules;

namespace MySuccess.Api;

public record AcceptPurchase(Purchase Po, string Verification, bool Confirmed, string? Reason);
public record SalesDecision(bool Approve, bool Confirmed, string? Note);

internal static class Orders
{
    const string Kind="CustomerPO";
    static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    static Guid Actor(ClaimsPrincipal user)=>Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static DateOnly Today=>DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));
    static T Read<T>(string json)=>JsonSerializer.Deserialize<T>(json)!;
    static IQueryable<TallyEntry> Scope(ErpDb db,Guid company)=>db.TallyEntries.Where(x=>x.CompanyId==company);
    static IQueryable<TallyEntry> All(ErpDb db,Guid company)=>Scope(db,company).Where(x=>x.Kind==Kind);
    static IResult Conflict(string message)=>Results.Conflict(new{error=message});
    static string Reference(QuoteRevision q)=>$"Q-{q.EnquiryId}-R{q.Revision}";
    static object View(TallyEntry row)=>new{row.Id,status=row.Accepted,order=Read<PurchaseRecord>(row.Payload)};
    static IQueryable<QuoteRevision> Latest(ErpDb db,Guid company)=>db.QuoteRevisions.Where(q=>q.CompanyId==company &&
        q.Approved==true && !db.QuoteRevisions.Any(r=>r.CompanyId==company && r.EnquiryId==q.EnquiryId && r.Revision>q.Revision));
    static bool Valid(Purchase p)=>p!=null && !string.IsNullOrWhiteSpace(p.Number) && p.Number.Length<=80 &&
        p.Reference is {Length:>0 and <=60} && p.Buyer is {Length:>0 and <=200} && p.Address?.Length is not >1500 &&
        p.Terms?.Length is not >6000 && p.ExtraTerms?.Length is not >2000 && p.Items is {Length:>0 and <=100} &&
        p.Items.All(i=>i!=null && i.Sku is {Length:>0 and <=64} && i.Sku.Trim()==i.Sku && i.Unit is {Length:>0 and <=20}) &&
        (p.DocumentHash==null || p.DocumentHash.Length==64 && p.DocumentHash.All(char.IsAsciiHexDigit));

    internal static async Task<object> Counts(ErpDb db,Guid company)=>new {
        pending=await All(db,company).CountAsync(x=>x.Accepted=="Pending"),
        approved=await All(db,company).CountAsync(x=>x.Accepted=="Approved"),
        inbox=await Scope(db,company).CountAsync(x=>x.Kind=="MailEvent" && x.Accepted=="Purchase")
    };

    internal static void MapOrders(this WebApplication app)
    {
        var group=app.MapGroup("/api/purchase-orders").RequireAuthorization(p=>p.RequireRole(Roles.Admin,Roles.Sales));
        group.MapGet("",async (ErpDb db,ClaimsPrincipal user,AccountingProfile config,IConfiguration settings)=>{
            var company=user.CompanyId();
            var terms=await DocumentSettings.Get(db,company,config);
            var records=await All(db,company).AsNoTracking().OrderByDescending(x=>x.Id).ToListAsync();
            var active=records.Where(x=>x.Accepted!="Rejected").Select(x=>Read<PurchaseRecord>(x.Payload)).ToLookup(x=>x.EnquiryId);
            var quotes=await (from q in Latest(db,company) join e in db.Enquiries on q.EnquiryId equals e.Id
                where e.CompanyId==company && e.Status==EnquiryStatus.Quoted
                orderby q.Id descending select new{q,e.RequiredBy}).ToListAsync();
            var inbox=await Scope(db,company).Where(x=>x.Kind=="MailEvent" && x.Accepted=="Purchase")
                .OrderByDescending(x=>x.Id).ToListAsync();
            return new {today=Today,canExtract=OrderPdf.Enabled(settings,company),poDefaults=terms.For("PO"),salesTerms=terms.For("SO"),
                orders=records.Select(View),
                inbox=inbox.Select(x=>new{x.Id,message=Read<Receipt>(x.Payload).Message}),
                quotes=quotes.Select(x=>{
                    var q=x.q;
                    var sheet=Read<QuoteSheet>(q.Snapshot);
                    var lines=active[q.EnquiryId].SelectMany(r=>r.Po.Items).ToArray();
                    return new {q.Id,reference=Reference(q),sheet,x.RequiredBy,terms=Terms(sheet),
                        remaining=sheet.Items.Select(i=>Math.Max(0,i.Quantity-Used(lines,i.Sku)))};
                })};
        });
        group.MapPost("/validate",(Purchase po,ClaimsPrincipal user,ErpDb db,AccountingProfile config)=>
            Check(po,null,db,user,config));
        group.MapPost("",(AcceptPurchase input,ClaimsPrincipal user,ErpDb db,AccountingProfile config)=>
            TallyPilotRoutes.Atomic(db,()=>Check(input.Po,input,db,user,config)));
        group.MapPost("/{id:int}/review",(int id,SalesDecision input,ErpDb db,ClaimsPrincipal user)=>
            TallyPilotRoutes.Atomic(db,async ()=>{
                var company=user.CompanyId();
                var row=await All(db,company).SingleOrDefaultAsync(x=>x.Id==id);
                if(row==null)return Results.NotFound();
                if(row.Accepted!="Pending")return Conflict("Already reviewed. Refresh orders.");
                if(!input.Confirmed || input.Note?.Length>500 || (!input.Approve && string.IsNullOrWhiteSpace(input.Note)))
                    return Results.BadRequest(new{error="Confirm the decision and explain any rejection."});
                var saved=Read<PurchaseRecord>(row.Payload);
                if(input.Approve)
                {
                    var q=await Latest(db,company).SingleOrDefaultAsync(x=>x.Id==saved.Po.QuoteId);
                    if(q==null || saved.Quote.ValidUntil<Today || !await db.Enquiries.AnyAsync(e=>e.CompanyId==company &&
                        e.Id==q.EnquiryId && e.Status==EnquiryStatus.Quoted && e.CustomerId==saved.CustomerId &&
                        e.Customer!.CompanyId==company && e.Customer.IsActive))
                        return Conflict("Quote or buyer is no longer current. Reject this draft and verify the updated quotation.");
                }
                row.Payload=JsonSerializer.Serialize(saved with {ReviewedBy=Actor(user),ReviewedUtc=DateTime.UtcNow,ReviewNote=input.Note});
                if(!input.Approve)
                {
                    row.SourceKey="rejected-"+row.Id;
                    if(saved.Po.MailId is int mail)
                    {
                        var source=await Scope(db,company).SingleOrDefaultAsync(x=>x.Id==mail && x.Kind=="MailEvent" && x.Accepted=="Ordered");
                        if(source!=null)
                        {
                            source.Accepted="Purchase";
                            source.Payload=JsonSerializer.Serialize(Read<Receipt>(source.Payload) with {
                                Result="Purchase",Reason="Order rejected. Check corrections in Orders."});
                        }
                    }
                }
                row.Accepted=input.Approve?"Approved":"Rejected";
                return Results.Ok(View(row));
            })).RequireAuthorization(p=>p.RequireRole(Roles.Admin));
        group.MapPost("/extract",OrderPdf.Extract).RequireRateLimiting("mail");
    }

    static async Task<IResult> Check(Purchase po,AcceptPurchase? input,ErpDb db,ClaimsPrincipal user,AccountingProfile config)
    {
        if(!Valid(po))return Results.BadRequest(new{error="Enter the PO number, quote reference, buyer and one or more complete lines."});
        var company=user.CompanyId();
        var q=await Latest(db,company).SingleOrDefaultAsync(x=>x.Id==po.QuoteId);
        if(q==null)return Results.NotFound();
        var e=await db.Enquiries.SingleOrDefaultAsync(x=>x.CompanyId==company && x.Id==q.EnquiryId &&
            x.Status==EnquiryStatus.Quoted && x.Customer!.CompanyId==company && x.Customer.IsActive);
        if(e==null)return Conflict("Select a current approved quote for an active customer.");
        var quote=Read<QuoteSheet>(q.Snapshot);
        if(po.OrderDate<DateOnly.FromDateTime(q.CreatedUtc.AddMinutes(330)))
            return Conflict("Order date precedes the quoted revision. Check the date and quote reference.");
        var key=Hash(new{e.CustomerId,number=po.Number.Trim().ToUpperInvariant()});
        var rows=await All(db,company).Where(x=>x.Accepted!="Rejected").ToListAsync();
        if(rows.Any(x=>x.SourceKey==key))return Conflict("This customer PO number is already recorded. Check Sales orders.");
        var previous=rows.Select(x=>Read<PurchaseRecord>(x.Payload)).ToArray();
        if(po.DocumentHash!=null && previous.Any(x=>x.Po.DocumentHash==po.DocumentHash))
            return Conflict("This PDF was already used for an order.");
        var used=previous.Where(x=>x.EnquiryId==e.Id).SelectMany(x=>x.Po.Items).ToArray();
        var check=Compare(po,quote,Reference(q),e.RequiredBy,Today,used);
        TallyEntry? source=null;
        Receipt? receipt=null;
        if(po.MailId!=null)
        {
            source=await Scope(db,company).SingleOrDefaultAsync(x=>x.Id==po.MailId && x.Kind=="MailEvent" && x.Accepted=="Purchase");
            if(source==null)return Results.NotFound();
            receipt=Read<Receipt>(source.Payload);
            if(!string.Equals(receipt.Message.Sender,quote.Recipient,StringComparison.OrdinalIgnoreCase))
                check=check with {Errors=[..check.Errors,"The sender does not match the quotation recipient. Verify the customer before proceeding."]};
        }
        var settings=await DocumentSettings.Get(db,company,config);
        var salesTerms=string.Join("\n\n",new[]{settings.For("SO"),po.ExtraTerms}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        var poTerms=settings.For("PO");
        var verification=Hash(new{company,po,check,quote,salesTerms,poTerms});
        if(input==null)return Results.Ok(new{check,verification,salesTerms,poTerms});
        if(!input.Confirmed || verification!=input.Verification || check.Errors.Length>0)
            return Conflict("Check this PO again. Resolve errors and confirm the reviewed version.");
        if(input.Reason?.Length>500)return Results.BadRequest();
        if(check.Differences.Length>0 && (!user.IsInRole(Roles.Admin) || string.IsNullOrWhiteSpace(input.Reason)))
            return Conflict("An administrator must review each difference and record the agreed exception.");
        var now=DateTime.UtcNow;
        var record=new PurchaseRecord(e.CustomerId,e.Id,po,quote,check,poTerms,salesTerms,input.Reason,Actor(user),now);
        var row=new TallyEntry{CompanyId=company,Kind=Kind,SourceKey=key,Stamp=now,Accepted="Pending",
            Payload=JsonSerializer.Serialize(record)};
        db.Add(row);
        await db.SaveChangesAsync();
        if(source!=null && receipt!=null)
        {
            source.Accepted="Ordered";
            source.Payload=JsonSerializer.Serialize(receipt with {Result="Ordered",Reason=$"Linked to SO-{row.Id}."});
        }
        return Results.Ok(View(row));
    }
}
