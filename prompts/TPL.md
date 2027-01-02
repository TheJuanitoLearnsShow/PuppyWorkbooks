Just like it was done with @file:3-Services/PuppyWorkbooks.Integration/TPL/ExternalData/CSVInputDataProvider.cs , create a class that uses TPL to implements the logic that @file:3-Services/PuppyWorkbooks.Integration/Providers/CsvOutputProvider.cs  . Do not replace the class, just add an additional class in the TPL/ExternalData namespace. Do not worry about connecting it to the existing runner; the runner will be converted to TPL in the future, so treat the new class in solation with TPL

Do the same with the rest of the providers in src/PuppyWorkbooks/3-Services/PuppyWorkbooks.Integration/Providers .

