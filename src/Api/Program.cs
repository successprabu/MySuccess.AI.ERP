using MySuccess.Domain;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => Results.Redirect("/health"));
app.MapGet("/health", () => Results.Ok(Demo.Status));
app.MapPost("/api/demo/quotation", (Request request) =>
{
    try { return Results.Ok(Demo.Calculate(request)); }
    catch (ArgumentOutOfRangeException)
    {
        return Results.BadRequest(new { error = "Enter 0–100,000 whole units per item and at least one unit overall." });
    }
});
app.Run();
