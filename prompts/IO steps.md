For the `IInputProvider` classes allow the xml to define a mock CSV data set (could be a reference to a CSV filepath or could be inline) where the integration runner will use that mock data instead of actually calling the IO provider. A setting for the CLI would pass that "user mock data" for the integration runner to use. The setting could be "ALL" to use mock data for all or a comma spearated string to define the IO steps ids to use a mock for


--------------------

UseMockDataForSteps also needs to apply to IO Output Providers, but for those the mock mode is to just not connect or write to the file bu silenty ignore the input rows.

--------------------

Create an additional Input and Output provider that follows the same pattern as SQL and CSV but instead:

HttpInputProvider: calls an API expecting JSON and the allows configuring the json path to use as the input collection. Then it yields a record for each object in that collection. 

HttpOutputProvider: calls an API with payload being the JSON representation of the input row. Allow a configuration option in the provider to send the input row as xml or csv instead.

Have class that has common settings for both HTTP providers, with options for:
- Base URL
- HTTP Client Name (for .net dependency injection)
- optional OAuth2 client id and secret, scope and Token URL and HTTP Client Name (for .net dependency injection) for when calling the token endpoint
- optional static HTTP headers to populate in each request
- optional Client certificate thumbprint to be loaded from the windows certificate storage

Allow the providers to point to the base HTTP configuration object
==============
for the following attributes of the input and output providers and the HttpConfiguration:
- FilePath
- ConnectionString
- TableName
- Query
- Endpoint
- JsonPath
- XmlItemElement
- XmlRootElement
- XmlRecordElement
- BaseUrl
- OAuthClientId
- OAuthClientSecret
- OAuthScope
- OAuthTokenUrl
- ClientCertificateThumbprint
- Under HttpHeader, Value of Header

, allow an alternate attribute that can pull the value from the inputRow. E.g.: 

```xml
<XmlOutput Id="xml" FilePathFromField="MyFieldNameFromInputRow" XmlRootElement="Items" XmlRecordElement="Item" />
```


Then in the integration execution, inject that value.

===================
Add a new integration step (RunIntegration) to allow calling another integration and pass the current row or just one of the fields in the current row. The data would be sent to the child integration via a memory input provider. If one does not exist in the called provider, then ignore data passed. If the data passed is a powerfx table, adjut the input provider so that it can support yielding rows from that table.
===================

Add new step (ForEach) that yields input rows from a PowerFX table from the current input row. For example, if there was a mapping step that assigned a powerfx table to FieldB then this new step would allow the steps within the ForEach section to run per every row in  FieldB. Alternatively, it could call another integration in another file and pass that table as the input to the other in-memory input (you may need to adjust the memory input provider to support getting collection of InputRows as inputs). The new step is basically a for each loop. 



==========
Providers should not be separated into Input and Output providers. Instead, a "provider" step should be able to take input rows (even a dummy row if it is the first step in the integration) and output rows. CSV and JSON providers might be tricky as there is a difference between reading a file and writing a file. For those, the reading and writigin can still be separate classes, but implementing the same common "IExternalDataStep" that takes in one IntegrationRecord row (or null) and yields multiple IntegrationRecord to the integration stream. 

For file based data providers, such as CSV, have the two existing separate classes implement IExternalDataStep. In the output case, yield the same row it ingested but appending the line number field and file path to which it went. 

You may remove the output classes that make no sense with the new pattern. You will still need to keep the file output ones because it does make a difference between regarding a file and outputting a file

NO THIS IS NOT GOING TO WORJ BECASUE OF THE BULK INOUT OF ROWS (I.E. A CSV FILE getting 1K rows to write as inout, unless we write one line at the time and close the output when the whole integration ends)


public interface IExternalDataStep : IAsyncDisposable
{
    IAsyncEnumerable<IntegrationRecord> ReadAsync(IntegrationRecord? input = null, CancellationToken cancellationToken = default);
}


=================
Add an integration step, but for sorting. That way, the final set of operations is map, filter, reduce and sort