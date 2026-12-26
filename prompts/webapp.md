
In src/PuppyWorkbooks/5-Presentation/Web/PuppyWorkbooksWebApp/PuppyWorkbooksWebApp.csproj using typescript (no UI framweworks, just simple web components) create a web UI that has a component to edit and run PuppyWorkbook Worksheets:

For editing Worksheets:

- maintains a list of WorkCell (from PuppyWorkSheets namespace), as a WorkSheet.
- visually it has a list of the WorkCell in the left side. On the right side is the form to edit the details of the selected formula entry. Each entry contains name, formula, comments
- the app allows saving the viewmodel to xml via a button. It also allows opening and existing xml file. Each WorkSheet has its own name, editable from the app


- toolbar UI in page also has a button to run all the WorkCell or all up to the selected WorkCell. the code to run would be the same code that teh CLI (src/PuppyWorkbooks/5-Presentation/CLI/PuppyWorkbooks.CLI/PuppyWorkbooks.CLI.csproj) uses to run worksheets. Allow the same option that the CLI has for running worksheets.

- follow the most visually appealing fluent design techniques. For desktop or tablet: List of celss to the left and edit form to the right to be separated by splitter. In mobile, allow the form to expand the whole screen with a cancel or save button to go back to the list.

There was some work prior in src/PuppyWorkbooks/5-Presentation/PuppyWorkbooks.App.WinForms/wwwroot/worksheet-editor that was an attempt at doing a webview GUI in winforms, but you can start from scratch to make it better for a web app.

src/PuppyWorkbooks/5-Presentation/CLI/PuppyWorkbooks.CLI/PuppyWorkbooks.CLI.csproj