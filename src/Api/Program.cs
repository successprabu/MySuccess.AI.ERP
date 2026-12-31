using MySuccess.Domain;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options => options.AddPolicy("QuotationPreview", policy =>
    policy.WithOrigins("https://insightful-mediumaquamarine-ibis-94.hostingersite.com")
          .WithMethods("POST")
          .WithHeaders("Content-Type")));
var app = builder.Build();
app.UseCors();

app.MapGet("/", () => Results.Redirect("/health"));
app.MapGet("/health", () => Results.Ok(Demo.Status));
app.MapPost("/api/demo/quotation", (Request request) =>
{
    try { return Results.Ok(Demo.Calculate(request)); }
    catch (ArgumentOutOfRangeException)
    {
        return Results.BadRequest(new { error = "Enter 0-100,000 whole units per item and at least one unit overall." });
    }
}).RequireCors("QuotationPreview");
app.Run();
