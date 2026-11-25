using TravelPlanner.Api.Agents;
using TravelPlanner.Api.Chat;
using TravelPlanner.Api.Conversations;
using TravelPlanner.Api.Data;
using TravelPlanner.Api.Guardrails;
using TravelPlanner.Api.Http;
using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Llm;
using TravelPlanner.Api.Memories;
using TravelPlanner.Api.Observability;
using TravelPlanner.Api.Planning;
using TravelPlanner.Api.Tools;
using TravelPlanner.Api.Trips;
using TravelPlanner.Api.Users;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability();
builder.Services.AddProblemDetails();
builder.Services.AddValidation();
builder.Services.AddOpenApi();
builder.Services.AddAiRateLimiting(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddAppData(builder.Configuration);
builder.Services.AddConversations();
builder.Services.AddMemories();
builder.Services.AddTrips();
builder.Services.AddScoped<UserDataService>();
builder.Services.AddGuardrails();
builder.Services.AddLlm();
builder.Services.AddKnowledge();
builder.Services.AddTravelTools();
builder.Services.AddSingleton<ChatService>();
builder.Services.AddSingleton<PlannerService>();
builder.Services.AddSingleton<PlanningTeam>();

var app = builder.Build();

await app.Services.InitializeDataAsync();
await app.Services.InitializeKnowledgeAsync();

// In Development, binding failures (bad JSON, missing X-User-Id) throw BadHttpRequestException; keep their 400.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = ex => ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
});
app.UseRateLimiter();
app.MapChatEndpoints();
app.MapConversationEndpoints();
app.MapMemoryEndpoints();
app.MapTripEndpoints();
app.MapUserDataEndpoints();
app.MapPlanEndpoints();

if (app.Environment.IsDevelopment())
{
    // API description at /openapi/v1.json.
    app.MapOpenApi();
    app.MapKnowledgeEndpoints();
}

app.Run();
