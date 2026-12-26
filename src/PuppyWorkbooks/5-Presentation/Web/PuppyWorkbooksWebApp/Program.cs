using System.Text;
using PuppyWorkbooks;
using PuppyWorkbooks.Serialization;
using PuppyWorkbooksWebApp.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddSingleton<WorkSheetSerializer>();
builder.Services.AddSingleton<WorkbookInterpreter>();
builder.Services.AddSingleton<WorksheetEditorService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthorization();

app.MapPost("/api/worksheets/open", async (HttpRequest request, WorksheetEditorService service,
    CancellationToken cancellationToken) =>
{
    using var reader = new StreamReader(request.Body, Encoding.UTF8);
    var xml = await reader.ReadToEndAsync(cancellationToken);
    try
    {
        return Results.Ok(service.OpenXml(xml));
    }
    catch (Exception exception) when (exception is InvalidOperationException or System.Xml.XmlException)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapPost("/api/worksheets/save", (WorksheetDocument worksheet, WorksheetEditorService service) =>
{
    try
    {
        return Results.Content(service.SaveXml(worksheet), "application/xml; charset=utf-8", Encoding.UTF8);
    }
    catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapPost("/api/worksheets/run", async (WorksheetRunRequest request, WorksheetEditorService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.RunAsync(request, cancellationToken));
    }
    catch (Exception exception) when (exception is not OperationCanceledException)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapStaticAssets();
app.MapRazorPages()
    .WithStaticAssets();

app.Run();