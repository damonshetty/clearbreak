using ClearBreak.Api.Security;
using ClearBreak.Core.Domain;
using ClearBreak.Infrastructure;
using ClearBreak.Infrastructure.Desk;
using ClearBreak.Infrastructure.Eval;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddClearBreak(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler(error =>
{
    error.Run(async context =>
    {
        var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        var exception = feature?.Error;
        var status = exception is DeskException desk ? desk.StatusCode : StatusCodes.Status500InternalServerError;
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new
        {
            title = status == StatusCodes.Status500InternalServerError ? "Request failed" : "The decision was not recorded",
            status,
            detail = status == StatusCodes.Status500InternalServerError
                ? "Unexpected error."
                : exception?.Message
        });
    });
});

app.MapGet("/api/health", (IBreakDesk desk) => Results.Ok(desk.Health()));

app.MapGet("/api/breaks", (string? fund, string? type, string? status, string? q, IBreakDesk desk) =>
{
    if (q is { Length: > 80 })
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["Search text is limited to 80 characters."] });
    }

    IEnumerable<QueueItemView> items = desk.Queue();
    if (!string.IsNullOrWhiteSpace(fund))
    {
        items = items.Where(item => item.FundCode.Equals(fund, StringComparison.OrdinalIgnoreCase));
    }

    if (!string.IsNullOrWhiteSpace(type))
    {
        items = items.Where(item => item.BreakType.Equals(type, StringComparison.OrdinalIgnoreCase));
    }

    if (!string.IsNullOrWhiteSpace(status))
    {
        items = items.Where(item => item.Status.Equals(status, StringComparison.OrdinalIgnoreCase));
    }

    if (!string.IsNullOrWhiteSpace(q))
    {
        items = items.Where(item =>
            item.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            item.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            item.FundName.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    return Results.Ok(items.ToList());
});

app.MapGet("/api/breaks/{id}", (string id, IBreakDesk desk) =>
{
    if (!IsSafeId(id))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["id"] = ["Break id is not valid."] });
    }

    var detail = desk.Detail(id);
    return detail is null ? Results.NotFound() : Results.Ok(detail);
});

app.MapPost("/api/breaks/{id}/decisions", (string id, DecisionBody body, IBreakDesk desk) =>
{
    if (!IsSafeId(id))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["id"] = ["Break id is not valid."] });
    }

    var errors = DecisionValidator.Validate(body.Reviewer, body.Decision, body.Note);
    if (errors.Count > 0)
    {
        return Results.ValidationProblem(errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
    }

    var decision = Enum.Parse<DecisionKind>(body.Decision!, ignoreCase: true);
    var entry = desk.Decide(id, body.Reviewer ?? "", decision, body.Note ?? "");
    return Results.Created($"/api/governance/{entry.Id}", entry);
});

app.MapGet("/api/governance", (string? breakId, IBreakDesk desk) =>
{
    if (breakId is not null && !IsSafeId(breakId))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["breakId"] = ["Break id is not valid."] });
    }

    return Results.Ok(desk.Governance(breakId));
});

app.MapGet("/api/eval-summary", () =>
{
    var path = EvalPaths.FindEvalSummaryFile();
    if (path is null)
    {
        return Results.Json(new { available = false, detail = "No committed eval summary was found. Run the eval runner." });
    }

    return Results.Content(File.ReadAllText(path), "application/json");
});

app.MapGet("/api/model-comparison", async (string? mode, CancellationToken ct) =>
{
    if (mode is not null && mode is not ("recorded" or "live"))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["mode"] = ["Mode must be recorded or live."] });
    }

    return Results.Ok(await ModelComparison.RunAsync(mode, cancellationToken: ct));
});

app.MapGet("/api/versions", () => Results.Ok(PromotionHistory.Read()));

app.MapGet("/api/docs/{name}", (string name) =>
{
    if (name is not ("model-card" or "register"))
    {
        return Results.NotFound();
    }

    return Results.Ok(DocText.Load(name));
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapFallbackToFile("index.html");
app.Run();

static bool IsSafeId(string id) =>
    id.Length is > 0 and <= 40 && id.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-');

internal sealed record DecisionBody(string? Reviewer, string? Decision, string? Note);

public partial class Program;
