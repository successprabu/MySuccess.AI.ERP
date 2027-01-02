using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MySuccess.Domain;

namespace MySuccess.Api;

public record MailSettings([Required,EmailAddress,StringLength(200)] string Mailbox,
    [Required] decimal? TaxPercent, [Range(1,90)] int ValidDays, bool AutoDraft);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record MailLine(string Sku, decimal Quantity, string Unit, string Evidence);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record MailExtraction(string Intent, bool NeedsReview, DateOnly? RequiredBy, MailLine[] Lines, PurchaseHint? Purchase = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record IncomingMail([Required,StringLength(200)] string Mailbox, [Required,StringLength(160)] string MessageId,
    [Required,StringLength(254)] string Sender, [Required,StringLength(6000)] string Text,
    DateTimeOffset SentAt, bool HasAttachments, MailExtraction? Extraction);
public record MailDecision(bool Dismiss, MailLine[]? Lines, DateOnly? RequiredBy,
    int? CustomerId = null, bool VerifyAlternate = false);
record SenderLink(int CustomerId, Guid VerifiedBy, int MailId);
record MailPolicy(MailSettings Settings, Guid Actor);
record Receipt(IncomingMail Message, string Result, string Reason, int? QuoteId = null,
    Guid? ReviewedBy = null, DateTime? ReviewedAt = null, bool Simulation = false);

public static class MailAgent
{
    const string Binding = "MailBinding", Event = "MailEvent";
    static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    static string SenderKey(string sender) => Hash(sender.Trim().ToLowerInvariant());
    static Guid Actor(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static T Read<T>(string value) => JsonSerializer.Deserialize<T>(value)!;
    static IQueryable<TallyEntry> Inbox(ErpDb db, Guid id) =>
        db.TallyEntries.Where(x => x.Kind == Event && x.CompanyId == id);
    static IQueryable<TallyEntry> Keys(ErpDb db) => db.TallyEntries.Where(x => x.Kind == Binding);
    static bool Live(TallyEntry? row) => row?.Accepted is {Length:64} && row.Stamp > DateTime.UtcNow.AddDays(-30);
    static IResult Error(string reason) => Results.Conflict(new {error=reason});
    static object View(TallyEntry row, int? alternateId = null)
    {
        var r = Read<Receipt>(row.Payload);
        return new { alternateId, row.Id, row.Stamp, enquiryId = row.TargetId, r.Message, r.Result, r.Reason, r.QuoteId, r.ReviewedAt, r.Simulation };
    }

    public static void MapMailAgent(this WebApplication app)
    {
        var sales = app.MapGroup("/api/mail-agent").RequireAuthorization(p=>p.RequireRole(Roles.Admin,Roles.Sales));
        sales.MapGet("/inbox", async (ClaimsPrincipal user, ErpDb db, int? before) =>
        {
            var company = user.CompanyId();
            var key = await Keys(db).AsNoTracking().SingleOrDefaultAsync(x=>x.CompanyId==company);
            var rows = await Inbox(db,company).AsNoTracking().Where(x=>before==null || x.Id<before)
                .OrderByDescending(x=>x.Id).Take(25).ToListAsync();
            var hashes=rows.Select(row=>SenderKey(Read<Receipt>(row.Payload).Message.Sender)).Distinct().ToArray();
            var links=hashes.Length==0 ? new Dictionary<string,int>() : await db.TallyEntries.AsNoTracking()
                .Where(x=>x.CompanyId==company && x.Kind=="MailAlias" && hashes.Contains(x.SourceKey))
                .ToDictionaryAsync(x=>x.SourceKey,x=>Read<SenderLink>(x.Payload).CustomerId);
            return new { enabled=Live(key), expires=key?.Stamp.AddDays(30),
                settings=key==null ? null : Read<MailPolicy>(key.Payload).Settings, rows=rows.Select(row=>View(row,links.TryGetValue(SenderKey(Read<Receipt>(row.Payload).Message.Sender),out var id) ? id : null)) };
        });
        sales.MapPost("/{id:int}/unlink/{customerId:int}", (int id,int customerId, ClaimsPrincipal user,ErpDb db)=>
            TallyPilotRoutes.Atomic(db,async ()=>{
                var company=user.CompanyId();
                var row=await Inbox(db,company).SingleOrDefaultAsync(x=>x.Id==id);
                if(row==null) return Results.NotFound();
                var hash=SenderKey(Read<Receipt>(row.Payload).Message.Sender);
                var link=await db.TallyEntries.SingleOrDefaultAsync(x=>x.CompanyId==company &&
                    x.Kind=="MailAlias" && x.SourceKey==hash);
                if(link==null || Read<SenderLink>(link.Payload).CustomerId!=customerId)
                    return Error("The sender link changed. Refresh the inbox.");
                link.Kind="AliasHistory";
                link.SourceKey=link.Id.ToString(CultureInfo.InvariantCulture);
                link.Accepted=JsonSerializer.Serialize(new { revokedBy=Actor(user), revokedAt=DateTime.UtcNow });
                return Results.NoContent();
            })).RequireAuthorization(p=>p.RequireRole(Roles.Admin));

        sales.MapPost("/configure", (MailSettings input, ClaimsPrincipal user, ErpDb db) =>
            TallyPilotRoutes.Atomic(db,async () =>
            {
                if (input.TaxPercent is not decimal tax || tax < 0 || tax > 100 || decimal.Round(tax,2)!=tax ||
                    input.Mailbox.Any(char.IsWhiteSpace)) return Results.BadRequest(new {error="Check mailbox and tax percentage."});
                var company=user.CompanyId();
                var address=input.Mailbox.Trim().ToLowerInvariant();
                var source=Hash(address);
                if (await Keys(db).AnyAsync(x=>x.CompanyId!=company && x.SourceKey==source))
                    return Error("Choose a distinct test mailbox.");
                var row=await Keys(db).SingleOrDefaultAsync(x=>x.CompanyId==company);
                if (row==null) db.Add(row=new TallyEntry {CompanyId=company, Kind=Binding,SourceKey=source,Payload=""});
                if (row.SourceKey!=source) return Error("Mailbox changes require a reviewed handover.");
                var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                row.Payload=JsonSerializer.Serialize(new MailPolicy(input with {Mailbox=address},Actor(user)));
                row.Stamp=DateTime.UtcNow;
                row.Accepted=Hash(key);
                return Results.Ok(new {key});
            })).RequireAuthorization(p=>p.RequireRole(Roles.Admin));
        sales.MapPost("/revoke", (ClaimsPrincipal user,ErpDb db)=>TallyPilotRoutes.Atomic(db,async ()=>{
            var company=user.CompanyId();
            var row=await Keys(db).SingleOrDefaultAsync(x=>x.CompanyId==company);
            if(row!=null) row.Accepted=null;
            return Results.NoContent();
        })).RequireAuthorization(p=>p.RequireRole(Roles.Admin));

        // Separate intake credential. No bearer token or request-supplied tenant selection.
        app.MapPost("/api/automation/v1/gmail", (HttpRequest req, IncomingMail input, ErpDb db, AccountingProfile config) =>
            TallyPilotRoutes.Atomic(db,async () =>
            {
                var key=req.Headers["X-Mail-Key"].ToString();
                if(key.Length!=64 || req.Headers.ContainsKey("X-Erp-Company") || req.Headers.ContainsKey("Authorization"))
                    return Results.Unauthorized();
                var digest=Hash(key);
                var keys=await Keys(db).Where(x=>x.Accepted==digest).Take(2).ToListAsync();
                if(keys.Count!=1 || !Live(keys[0]) || !CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(keys[0].Accepted!),Encoding.ASCII.GetBytes(digest))) return Results.Unauthorized();
                if((DateTimeOffset.UtcNow-input.SentAt).Duration()>TimeSpan.FromMinutes(5)) return Results.BadRequest();
                return await Receive(input,keys[0],db,config,false);
            })).RequireRateLimiting("mail");
        sales.MapPost("/simulate", (ClaimsPrincipal user,IncomingMail input, ErpDb db,AccountingProfile config) =>
            TallyPilotRoutes.Atomic(db,async ()=>{
                var company=user.CompanyId();
                var key=await Keys(db).SingleOrDefaultAsync(x=>x.CompanyId==company);
                if(!Live(key)) return Error("Configure a test mailbox first.");
                return await Receive(input,key!,db,config,true);
            })).RequireAuthorization(p=>p.RequireRole(Roles.Admin));
        sales.MapPost("/{id:int}/purchase", (int id, ClaimsPrincipal user,ErpDb db)=>
            TallyPilotRoutes.Atomic(db,async ()=>{
                var row=await Inbox(db,user.CompanyId()).SingleOrDefaultAsync(x=>x.Id==id);
                if(row==null)return Results.NotFound();
                var r=Read<Receipt>(row.Payload);
                if(r.Simulation || r.Result is not ("Review" or "Purchase"))return Error("Already handled or simulated.");
                bool route=r.Result=="Review";
                row.Accepted=route?"Purchase":null;
                row.Payload=JsonSerializer.Serialize(r with {Result=route?"Purchase":"Review",ReviewedBy=Actor(user),
                    ReviewedAt=DateTime.UtcNow,Reason=route?"Open Orders to review this PO.":"Returned to email review."});
                return Results.NoContent();
            }));
        sales.MapPost("/{id:int}/review", (int id, MailDecision input, ClaimsPrincipal user, ErpDb db,AccountingProfile config) =>
            TallyPilotRoutes.Atomic(db,async ()=>{
                var company=user.CompanyId();
                var row=await Inbox(db,company).SingleOrDefaultAsync(x=>x.Id==id);
                if(row==null) return Results.NotFound();
                var r=Read<Receipt>(row.Payload);
                if(r.Result!="Review") return Error("This message was already handled.");
                var actor=Actor(user);
                r=r with {ReviewedBy=actor,ReviewedAt=DateTime.UtcNow};
                if(input.Dismiss) r=r with {Result="Dismissed",Reason="Closed by reviewer"};
                else
                {
                    var key=await Keys(db).SingleOrDefaultAsync(x=>x.CompanyId==company);
                    if(!Live(key)) return Error("Reconnect the mailbox first.");
                    if(r.Message.HasAttachments) return Error("Review attachments separately. No automated processing.");
                    config.SelectCompany(company);
                    r=await Draft(db,config,row,r,Read<MailPolicy>(key!.Payload),input.Lines,input.RequiredBy,actor,
                        input.CustomerId,input.VerifyAlternate && user.IsInRole(Roles.Admin));
                    if(r.Result=="Review") return Error(r.Reason);
                }
                row.Payload=JsonSerializer.Serialize(r);
                return Results.Ok(View(row));
            }));
    }

    static async Task<IResult> Receive(IncomingMail input,TallyEntry key,ErpDb db,AccountingProfile config,bool simulation)
    {
        var policy=Read<MailPolicy>(key.Payload);
        if(!string.Equals(policy.Settings.Mailbox,input.Mailbox,StringComparison.OrdinalIgnoreCase)) return Results.Unauthorized();
        if(input.Extraction?.Purchase?.Items?.Length>100 || (input.Extraction?.Purchase!=null && JsonSerializer.Serialize(input.Extraction.Purchase).Length>20000) || input.Extraction?.Lines?.Length>50 || input.Text.Length>6000 || string.IsNullOrWhiteSpace(input.MessageId))
            return Results.BadRequest();
        var company=key.CompanyId;
        var source=Hash((simulation?"sim:":"gmail:")+key.SourceKey+":"+input.MessageId);
        var prior=await Inbox(db,company).SingleOrDefaultAsync(x=>x.SourceKey==source);
        if(prior!=null)
        {
            var existing=Read<Receipt>(prior.Payload);
            if(existing.Message.Sender!=input.Sender || existing.Message.Text!=input.Text ||
               existing.Message.HasAttachments!=input.HasAttachments) return Error("Conflicting message reference.");
            return Results.Ok(new {prior.Id,existing.Result,duplicate=true});
        }
        var row=new TallyEntry {CompanyId=company,Kind=Event,SourceKey=source,Stamp=DateTime.UtcNow,Payload=""};
        var r=new Receipt(input,"Review","Check the original message and enter verified lines.",Simulation:simulation);
        var a=input.Extraction;
        if(!simulation && a?.Intent=="purchase_order")
        {
            row.Accepted="Purchase";
            r=r with {Result="Purchase",Reason="Open Orders to compare this PO with an approved quotation."};
        }
        else if(input.HasAttachments) r=r with {Reason="Attachment or incomplete body. Inspect separately."};
        else if(!policy.Settings.AutoDraft) r=r with {Reason="Manual review enabled."};
        else if(a is {Intent:"enquiry",NeedsReview:false,Lines:{Length:>0}} &&
            (a.RequiredBy==null || input.Text.Contains(a.RequiredBy.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))))
        {
            config.SelectCompany(company);
            r=await Draft(db,config,row,r,policy,a.Lines,a.RequiredBy,null);
        }
        row.Payload=JsonSerializer.Serialize(r);
        db.Add(row);
        await db.SaveChangesAsync();
        return Results.Ok(new {row.Id,r.Result,duplicate=false});
    }

    static bool Evidence(string text,MailLine line)
    {
        if(string.IsNullOrWhiteSpace(line.Evidence) || line.Evidence.Length>300 ||
            !text.Contains(line.Evidence,StringComparison.Ordinal)) return false;
        var tokens=Regex.Matches(line.Evidence,@"[\p{L}\p{N}_./+-]+").Select(m=>m.Value.TrimEnd('.')).ToList();
        foreach(var word in new[]{line.Sku,line.Unit})
        {
            var i=tokens.FindIndex(t=>string.Equals(t,word,StringComparison.OrdinalIgnoreCase));
            if(i<0) return false;
            tokens.RemoveAt(i);
        }
        var amounts=tokens.Where(t=>t.Any(char.IsDigit)).ToArray();
        return amounts.Length==1 && decimal.TryParse(amounts[0],NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out var qty) && qty==line.Quantity;
    }

    static async Task<Receipt> Draft(ErpDb db,AccountingProfile config,TallyEntry row,Receipt r,
        MailPolicy policy,MailLine[]? lines,DateOnly? requiredBy,Guid? reviewer, int? customerId=null, bool verifyAlternate=false)
    {
        Receipt Hold(string reason)=>r with {Reason=reason};
        var company=row.CompanyId;
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));
        if(requiredBy<today) return Hold("Check requested delivery date.");
        if(lines==null || lines.Length is <1 or >50 || lines.Any(l=>l==null || string.IsNullOrWhiteSpace(l.Sku) ||
            string.IsNullOrWhiteSpace(l.Unit) || l.Sku.Length>64 || l.Unit.Length>20 || l.Quantity is <=0 or >1000000000 ||
            decimal.Round(l.Quantity,3)!=l.Quantity) || lines.Select(l=>l.Sku).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=lines.Length)
            return Hold("Use unique SKUs, valid units and positive quantities.");
        if(reviewer==null && (lines.Any(l=>!Evidence(r.Message.Text,l)) ||
            lines.Select(x=>x.Evidence).Distinct().Count()!=lines.Length))
            return Hold("Verify SKU, quantity and unit against the original text.");
        var sender=r.Message.Sender.Trim().ToLowerInvariant();
        if(!new EmailAddressAttribute().IsValid(sender)) return Hold("Check the sender separately.");
        var active=db.Customers.Where(x=>x.CompanyId==company && x.IsActive);
        var primary=active.Where(x=>x.Email!=null && x.Email.Trim().ToLower()==sender);
        var buyers=await primary.Take(2).ToListAsync();
        var senderKey=SenderKey(sender);
        var link=await db.TallyEntries.SingleOrDefaultAsync(x=>x.CompanyId==company &&
            x.Kind=="MailAlias" && x.SourceKey==senderKey);
        int? linked=link==null ? null : Read<SenderLink>(link.Payload).CustomerId;
        // An alternate sender never authorizes unattended drafting or replaces the recipient.
        if(reviewer==null && linked!=null) return Hold("Review the verified alternate sender.");
        bool remember=false;
        if(buyers.Count>0)
        {
            if(customerId!=null) buyers=await primary.Where(x=>x.Id==customerId).ToListAsync();
            if(buyers.Count!=1) return Hold("Select the matching active customer for this email.");
        }
        else
        {
            if(customerId==null) return Hold("Create a customer or select a verified alternate sender.");
            if(linked!=customerId)
            {
                if(!verifyAlternate || reviewer==null || linked!=null || r.Simulation)
                    return Hold("An administrator must verify this alternate address for the selected customer.");
                remember=true;
            }
            buyers=await active.Where(x=>x.Id==customerId).ToListAsync();
            if(buyers.Count!=1 || !new EmailAddressAttribute().IsValid(buyers[0].Email ?? ""))
                return Hold("Choose an active customer with a valid primary email.");
        }
        var skus=lines.Select(l=>l.Sku).ToArray();
        var products=await db.Products.Where(x=>x.CompanyId==company && x.IsActive && skus.Contains(x.Sku)).ToListAsync();
        var enquiry=new Enquiry {CompanyId=company, Customer=buyers[0], CustomerId=buyers[0].Id,
            Source=r.Simulation?"email-test":"gmail",EventId=row.SourceKey,RequiredBy=requiredBy,
            ReceivedAtUtc=row.Stamp,Status=EnquiryStatus.Open,Notes="Mail intake · verify source and recipient before approval."};
        foreach(var line in lines)
        {
            var matches=products.Where(p=>p.Sku.Equals(line.Sku,StringComparison.OrdinalIgnoreCase) &&
                p.Unit.Equals(line.Unit,StringComparison.OrdinalIgnoreCase)).ToList();
            if(matches.Count!=1) return Hold("Check the active SKU and unit for every line.");
            enquiry.Lines.Add(new EnquiryLine {ProductId=matches[0].Id,Product=matches[0],Quantity=line.Quantity});
        }
        var check = new QuoteCheck();
        if(await TallyPilotRoutes.BlockReason(db,config,enquiry,check) is {} reason) return Hold(reason);
        var until=today.AddDays(policy.Settings.ValidDays);
        if(Quotations.Price(enquiry,until,policy.Settings.TaxPercent!.Value) is not {} preliminary ||
            preliminary.Items.Any(i=>i.Amount<=0)) return Hold("Check approved pricing.");
        if(remember)
        {
            // TargetId stays null because several senders can belong to the same customer.
            db.Add(new TallyEntry {CompanyId=company,Kind="MailAlias",SourceKey=senderKey,
                Stamp=DateTime.UtcNow,Payload=JsonSerializer.Serialize(new SenderLink(buyers[0].Id,reviewer!.Value,row.Id))});
        }
        db.Enquiries.Add(enquiry);
        await db.SaveChangesAsync();
        var sheet=Quotations.Price(enquiry,until,policy.Settings.TaxPercent!.Value)!;
        sheet=await DocumentSettings.Snapshot(db,config,enquiry,sheet,null);
        var quote=new QuoteRevision {CompanyId=company,EnquiryId=enquiry.Id,Revision=1,
            CreatedBy=reviewer??Guid.Empty,CreatedUtc=DateTime.UtcNow,Snapshot=JsonSerializer.Serialize(sheet)};
        db.QuoteRevisions.Add(quote);
        await db.SaveChangesAsync();
        row.TargetId=enquiry.Id;
        var warnings = check.Warnings;
        return r with {Result="Draft",Reason=(check.Notices.Count>0 ? "Review saved data and availability. " : "") +
            (warnings.Count==0 ? "Pending human approval. Nothing sent." :
            "Stock shortage at draft time: "+string.Join(", ",warnings.Select(w=>$"{w.Sku} ({w.Balance:0.###} {w.Unit})"))+
            ". Confirm availability before delivery. Pending human approval. Nothing sent."),QuoteId=quote.Id};
    }
}
