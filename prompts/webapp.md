
In src/PuppyWorkbooks/5-Presentation/Web/PuppyWorkbooksWebApp/PuppyWorkbooksWebApp.csproj using typescript (no UI framweworks, just simple web components) create a web UI that has a component to edit and run PuppyWorkbook Worksheets:

For editing Worksheets:

- maintains a list of WorkCell (from PuppyWorkSheets namespace), as a WorkSheet.
- visually it has a list of the WorkCell in the left side. On the right side is the form to edit the details of the selected formula entry. Each entry contains name, formula, comments
- the app allows saving the viewmodel to xml via a button. It also allows opening and existing xml file. Each WorkSheet has its own name, editable from the app


- toolbar UI in page also has a button to run all the WorkCell or all up to the selected WorkCell. the code to run would be the same code that teh CLI (src/PuppyWorkbooks/5-Presentation/CLI/PuppyWorkbooks.CLI/PuppyWorkbooks.CLI.csproj) uses to run worksheets. Allow the same option that the CLI has for running worksheets.

- follow the most visually appealing fluent design techniques. For desktop or tablet: List of celss to the left and edit form to the right to be separated by splitter. In mobile, allow the form to expand the whole screen with a cancel or save button to go back to the list.

There was some work prior in src/PuppyWorkbooks/5-Presentation/PuppyWorkbooks.App.WinForms/wwwroot/worksheet-editor that was an attempt at doing a webview GUI in winforms, but you can start from scratch to make it better for a web app.

src/PuppyWorkbooks/5-Presentation/CLI/PuppyWorkbooks.CLI/PuppyWorkbooks.CLI.csproj

=====
In src/PuppyWorkbooks/5-Presentation/Web/PuppyWorkbooksWebApp/PuppyWorkbooksWebApp.csproj using typescript (no UI framweworks, just simple web components) create a web UI that has a component to edit and run PuppyWorkbook Integrations (like PuppyWorkbooks.CLI.PuppyIntegrationWorker does in the CLI project at src/PuppyWorkbooks/5-Presentation/CLI/PuppyWorkbooks.CLI/PuppyWorkbooks.CLI.csproj): 


For editing the intgration sheet, you can use the xml schema at src/PuppyWorkbooks/3-Services/PuppyWorkbooks.Integration/Schemas/Integration.xsd to aid you. Similar to the worksheet editor, this integration editor need to have a left side list of steps, area for comments, mock data and a form to edit the options of each step and their comments.

- the app allows saving the integration to xml via a button. It also allows opening and existing xml integration file. Each IntegrationDefinition has its own name, editable from the app

- toolbar UI in page also has a button to rn the integration. the code to run would be the same code that the CLI (src/PuppyWorkbooks/5-Presentation/CLI/PuppyWorkbooks.CLI/PuppyWorkbooks.CLI.csproj) uses to run Integrations (PuppyWorkbooks.CLI.PuppyIntegrationWorker class). Allow the same option that the CLI has for running integrations, such as using mock scenarios.

- follow the most visually appealing fluent design techniques. 
    - For desktop or tablet: List of steps to the left and edit form to the right to be separated by splitter. Have an area for mock data wherever it makes more sense.
    - For mobile, allow the form to expand the whole screen with a cancel or save button to go back to the list. Allow dedicated screens for editing mock data as the mobile screen is too small.