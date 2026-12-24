using BotTest.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<CardIndex>();
builder.Services.AddSingleton<DeckLibrary>();
builder.Services.AddSingleton<BotControlService>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    try { await next(); }
    catch (Exception e) when (e is ArgumentException or FormatException or InvalidDataException or IOException or
                                HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
    {
        if (context.Response.HasStarted || context.RequestAborted.IsCancellationRequested) throw;
        context.Response.StatusCode = e is ArgumentException or FormatException or InvalidDataException ? 400 : 503;
        var message = e switch
        {
            ArgumentException => e.Message,
            HttpRequestException or TaskCanceledException => "Falha ao consultar a Konami. A tabela anterior foi preservada.",
            FormatException or InvalidDataException => context.Request.Path.StartsWithSegments("/api/decks/points")
                ? "A tabela da Konami mudou. Os pontos anteriores foram preservados." : "Código inválido. Cole o YDKE ou o código Omega completo.",
            _ => "Não foi possível acessar as versões salvas. Verifique a pasta de decklists."
        };
        await context.Response.WriteAsJsonAsync(new { message });
    }
});

var decks = app.MapGroup("/api/decks");
decks.MapGet("/cards", (CardIndex index) => index.Cards.Values);
decks.MapGet("/{id}", (string id, DeckLibrary lib) => lib.Get(id));
decks.MapPost("/{id}/preview", (string id, DeckEdit edit, DeckLibrary lib) => lib.Preview(id, edit));
decks.MapPost("/{id}/save", (string id, DeckEdit edit, DeckLibrary lib) => lib.Change(id, edit, false));
decks.MapPost("/{id}/activate", (string id, DeckEdit edit, DeckLibrary lib) => lib.Change(id, edit, true));
decks.MapPost("/points/override", (PointEdit edit, DeckLibrary lib) => lib.Override(edit));
decks.MapPost("/points/refresh", (DeckLibrary lib, CancellationToken ct) => lib.Refresh(ct));

app.MapGet("/api/options", (BotControlService controlService) =>
{
    return Results.Ok(controlService.GetOptions());
});

app.MapGet("/api/state", (BotControlService controlService) =>
{
    return Results.Ok(controlService.GetState());
});

app.MapPost("/api/selection", (SelectionRequest request, BotControlService controlService) =>
{
    var result = controlService.UpdateSelection(request.Format, request.DeckId);
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/duel/start", (BotControlService controlService) =>
{
    var result = controlService.StartDuel();
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/duel/rematch", (BotControlService controlService) =>
{
    var result = controlService.RequestRematch();
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/duel/reset", (BotControlService controlService) =>
{
    var result = controlService.ResetSelection();
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapPost("/api/logs/clear", (BotControlService controlService) =>
{
    var result = controlService.ClearRecentEvents();
    return result.Success ? Results.Ok(result) : Results.BadRequest(result);
});

app.MapFallbackToFile("index.html");

app.Run();
