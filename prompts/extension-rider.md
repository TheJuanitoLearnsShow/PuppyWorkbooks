Create plugin for rider that allows editing of PuppyWorkbooks xml files of both the integration and worksheet kind.

There is a vs code plugin you can use as reference at C:\sources\PuppyWorkbooks.VSCode\src\puppyworkbookseditor.

Ensure that this plugin does the following for any xml file opened in rider:

- detect if it is a PuppyWorkbooks integration file by detecting that the root node name is "Integration" and must follow the schema in Schemas/Integration.xsd. If the root node is "WorkSheet", then it is a worksheet type and needs to follow the schema in Schemas/WorkSheet.xsd.
- inside the "Formula" node xml, the code in there must follow PowerFX syntax (https://learn.microsoft.com/en-us/power-platform/power-fx/expression-grammar), allow RIder to provide syntax coloring and autocompletion for the PowerFX. Rider should provide autocomplaton for the names and params of all the formulas supported by PowerFX found in https://learn.microsoft.com/en-us/power-platform/power-fx/formula-reference-pac-cli inside that xml node's contents. Same in Value xml node under Variable node in WOrksheet 


=== vs code

Make sure that the vs code plugin does the following in the worksheet mode:

inside the "Formula" node xml, the code in there must follow PowerFX syntax (https://learn.microsoft.com/en-us/power-platform/power-fx/expression-grammar), allow RIder to provide syntax coloring and autocompletion for the PowerFX. Rider should provide autocomplaton for the names and params of all the formulas supported by PowerFX found in https://learn.microsoft.com/en-us/power-platform/power-fx/formula-reference-pac-cli inside that xml node's contents. Same in Value xml node under Variable node in WOrksheet 

===========
Add refactoring option where an inline Worksheet defined in one of the steps of an integration file can be extracted to
its own worksheet xml file and have the original sep reference the worksheet via file path reference to the new xml file
created for the worksheet. 