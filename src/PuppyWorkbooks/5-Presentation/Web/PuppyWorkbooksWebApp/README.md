# PuppyWorkbooks Worksheet Studio

This ASP.NET Core web app provides a framework-free TypeScript worksheet editor. XML files and JSON input files are read in the browser and their contents are sent to the app; the browser's local file paths are never used as server paths. Use **Save XML** to download the current worksheet. Worksheet variables and test scenarios are preserved when opening and saving XML.

## Build and run

From this directory:

```powershell
npm install
npm run build
dotnet run
```

The TypeScript source is `ClientApp/worksheet-editor.ts`. `npm run build` emits the tracked browser bundle at `wwwroot/js/worksheet-editor.js`.

## Execution trust boundary

Worksheet formulas are evaluated by the server with the same `WorkbookInterpreter` and custom functions used by the CLI. Custom functions can access server resources; for example, `FileLines` reads a file path supplied to a formula. This app's open, save, and run endpoints have no authentication or authorization layer. Run it only for worksheets from trusted users and keep it bound to a trusted local/development environment unless appropriate authentication, authorization, isolation, and resource limits are added.
