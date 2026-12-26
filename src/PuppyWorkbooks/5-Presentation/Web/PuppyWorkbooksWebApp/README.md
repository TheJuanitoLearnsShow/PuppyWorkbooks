# PuppyWorkbooks Web Studios

This ASP.NET Core web app provides framework-free TypeScript editors for worksheets and XML-defined integrations. The Worksheet Studio is at `/`; the Integration Studio is at `/integrations`. Both editors open local XML in the browser and save by downloading XML; a browser file path is never used as a server path.

The Integration Studio builds its step list and simple option fields from the linked `3-Services/PuppyWorkbooks.Integration/Schemas/Integration.xsd`. It preserves the loaded XML DOM and only replaces the specific option, note, mock-data, or advanced XML section the user edits. Complex step content (worksheets, switch branches, SQL parameters, and other nested configuration) is available under **Advanced XML**. Integration notes are stored in the schema's `<Comments>` element and step notes are stored as XML comments immediately before the step.

Use **Open XML** to load an integration, edit the name, step order, options, notes, mock scenarios, and run settings, then **Save XML** to download it. The run panel accepts the CLI-style `ALL` or comma-separated mock step IDs, a named scenario, debug tracing, and an optional JSON object for the first `MemoryInput`. `ALL` is selected by default. The editor sends the current unsaved XML to `/api/integrations/run`, which uses the same `IntegrationXmlSerializer` and `IntegrationRunner` as the CLI. Run results include read/written/excluded counts, final record, emitted memory-output records, and optional debug data.

Relative integration, worksheet, and mock file references used during a run are resolved from the server-side base directory configured by `PuppyWorkbooks:IntegrationBaseDirectory`; if it is unset, the web app content root is used. A child integration's own references are resolved relative to that child file. This setting is intentionally not inferred from the browser's opened file name.

## Build and run

From this directory:

```powershell
npm install
npm run build
dotnet run
```

The TypeScript sources are `ClientApp/worksheet-editor.ts` and `ClientApp/integration-editor.ts`. The integration editor delegates schema discovery, XML-document editing, mock scenarios, and run requests to focused classes in `ClientApp/`. `npm run build` emits the browser modules at `wwwroot/js/`; the Integration page loads `integration-editor.js` as an ES module. `npm test` runs focused tests for the editor services, including schema inheritance, namespace-aware XML edits, legacy mock sources, and run responses. The integration schema is exposed at `/api/integrations/schema` from the web app's copied output asset.

## Execution trust boundary

Worksheet formulas are evaluated by the server with the same `WorkbookInterpreter` and custom functions used by the CLI. Custom functions can access server resources; for example, `FileLines` reads a file path supplied to a formula. Integration runs can access server files, databases, HTTP endpoints, and secret providers, and non-mocked outputs can cause external side effects. The app has no authentication or authorization layer: keep it bound to a trusted local/development environment, run untrusted XML only with mocks, and do not expose it to untrusted users unless authentication, authorization, isolation, and resource limits are added. Opening and saving XML do not execute the integration or resolve secrets; execution does.
