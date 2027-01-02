# PuppyWorkbooks.Integration

Integrations are XML documents containing ordered external-data and transform steps.
A worksheet's last non-empty cell is its result.

```xml
<Integration Name="Customers">
  <Steps>
    <CsvInput Id="customers" FilePath="customers.csv" />
    <Map Id="normalize" OutputField="FullName">
      <Worksheet>
        <Name>Normalize</Name>
        <Cells>
          <WorkCell><Id>1</Id><Name>FullName</Name><Formula>FirstName &amp; " " &amp; LastName</Formula></WorkCell>
        </Cells>
      </Worksheet>
    </Map>
    <Filter Id="active">
      <Worksheet>
        <Cells>
          <WorkCell><Id>1</Id><Name>Keep</Name><Formula>Active = "true"</Formula></WorkCell>
        </Cells>
      </Worksheet>
    </Filter>
    <Sort Id="sortByName" Field="FullName" />
    <CsvOutput Id="archive" FilePath="archive.csv" />
  </Steps>
</Integration>
```

SQL, HTTP, and memory providers each use one step type and implement the same
row-in/rows-out contract. SQL executes a `Query` (or stored procedure) and emits
result rows, or uses `TableName` to insert the incoming row. HTTP sends the incoming
row when its method accepts a body and emits response rows; specify the method explicitly
when it is not `GET`. Memory data can be supplied programmatically as a source, while an
optional action can observe each row. File readers and writers remain separate steps.
Use the concrete input and output element names such as `CsvInput`, `JsonInput`, `CsvOutput`,
and `JsonOutput`; the former generic `IOInput` and `IOOutput` elements are not supported.

```xml
<Integration Name="UnifiedProviders">
  <Steps>
    <HttpProvider Id="read" HttpConfiguration="customerApi" Endpoint="customers" HttpMethod="GET" JsonPath="$.items" />
    <SqlProvider Id="archive" ConnectionString="..." TableName="Customers" />
  </Steps>
</Integration>
```

```csharp
var definition = new IntegrationXmlSerializer().DeserializeFile("integration.xml");
var result = await new IntegrationRunner().RunAsync(definition);
```

The CLI uses the TPL Dataflow runner. It keeps records ordered, uses bounded per-step queues, and
executes provider, reducer, and output operations through the TPL adapters and worksheet processors. Its
`maxDegreeOfParallelism` setting is available for processors that support parallel execution; stateful provider and
output writes remain serialized. `IntegrationResult.DebugData` is not currently populated by this runner. Child
integrations launched by it also use the TPL execution path. The legacy `IntegrationRunner` remains available to
library callers and is not removed:

```csharp
var result = await new TplIntegrationRunner(boundedCapacity: 100, maxDegreeOfParallelism: 1)
    .RunAsync(definition);
```

Worksheets may be defined inline, or loaded from a separate worksheet XML file.
The path is resolved relative to the integration file:

```xml
<Map Id="normalize">
  <Worksheet FilePath="worksheets/normalize.xml" />
</Map>
```

Use the `FilePath` name for worksheet and mock-data references.

The pipeline starts with one empty row unless the first step is a file input. Every
provider step then runs once per incoming row; returned fields are merged into that row,
with provider values taking precedence on name collisions. Provider settings can
interpolate incoming fields with `{{ input.FieldName }}`, for example
`<SqlProvider Id="details" ConnectionString="..."><Query>SELECT * FROM Details WHERE CustomerId = '{{ input.CustomerId }}'</Query></SqlProvider>`.

`ServiceBusInput` reads JSON-object messages from an Azure Service Bus topic subscription.
Provide `ConnectionString`, `TopicName`, and `SubscriptionName` attributes; the connection
string can use a configured secret, such as `ConnectionString="{{ secrets.ServiceBusConnection }}"`.
It drains available messages and ends after an empty receive interval. Each yielded message is
completed only after downstream processing advances successfully.

For SQL, provide a vendor-specific ADO.NET connection factory. The library deliberately
does not reference a database vendor package:

```csharp
var runner = new IntegrationRunner(new IntegrationRunnerOptions
{
    ConnectionFactory = cs => new Microsoft.Data.SqlClient.SqlConnection(cs)
});
```

HTTP providers can use a named configuration. Register its named clients in the host's
dependency-injection container and provide `HttpClientFactory` to the runner. `JsonPath`
selects object rows from the response; `PayloadFormat` controls the body format for methods
that accept a request body.

```xml
<Integration Name="Customers">
  <HttpConfigurations>
    <HttpConfiguration Name="customerApi" BaseUrl="https://api.example.com/" HttpClientName="customer-api"
                       OAuthClientId="client-id" OAuthClientSecret="secret" OAuthScope="api.read"
                       OAuthTokenUrl="https://identity.example.com/connect/token" OAuthHttpClientName="identity-api">
      <Headers><Header Name="X-Source" Value="PuppyWorkbooks" /></Headers>
    </HttpConfiguration>
  </HttpConfigurations>
  <Steps>
    <HttpProvider Id="read" HttpConfiguration="customerApi" Endpoint="customers" HttpMethod="GET" JsonPath="$.items" />
    <HttpProvider Id="write" HttpConfiguration="customerApi" Endpoint="archive" HttpMethod="POST" PayloadFormat="Xml" />
  </Steps>
</Integration>
```

Set `ClientCertificateThumbprint` on `HttpConfiguration` to load a client certificate
from the Windows CurrentUser or LocalMachine personal certificate store. JSON paths support
property traversal plus array indexes and wildcards, such as `$.data.items[*]`.

Map, filter, and reduce worksheets receive the current record as the Power Fx record
variable `InputRecord`, so fields can be referenced as `InputRecord.CustomerId`.
Direct input-column variables are also supplied for compatibility. Every formula cell in a map
becomes a field in the output record, keyed by the cell name; the output contains only those
mapped fields. `OutputField` is retained for XML compatibility but is no longer needed by map
execution.
Filters keep records when their final value is `true`. Reduce worksheets receive `State`
and the current record, and their final value becomes the configured state field. When
`GroupByField` is specified on a reduce step, reduction maintains a separate
state per distinct value of that field, yielding one resulting row per distinct group value.
`Sort` is a pipeline-level batch step: it waits until records reach that point, then orders
them by the configured `Field` before continuing. Sorting is stable, compares numbers
numerically and text case-insensitively, and is ascending by default; set `Descending="true"`
to reverse the order. It can follow map, filter, or reduce steps.
Provider steps add `<step-id>.Status`, `<step-id>.StatusMessage`, and
`<step-id>.AffectedRows` to the record yielded to subsequent steps.
CSV, JSON, and XML file outputs also add `<step-id>.FilePath` and
`<step-id>.LineNumber`, the one-based record ordinal within that output file (not a
physical line number). Providers implement `IExternalDataStep`, accepting a row and
yielding zero or more rows. File inputs and outputs also retain their reader/writer APIs.

Switches evaluate their worksheet once per input record. Each branch names a boolean
worksheet cell with `WorkCell`; branches whose cell is true run their nested steps in
declaration order. Unified providers inside a branch can emit multiple rows, each of
which continues through the remaining branch steps and the outer pipeline:

```xml
<Switch Id="choose">
  <Worksheet FilePath="worksheets/choose.xml" />
  <Branch WorkCell="IsPreferred">
    <Map Id="preferred"><Worksheet FilePath="worksheets/preferred.xml" /></Map>
  </Branch>
  <Branch WorkCell="IsFallback">
    <Map Id="fallback"><Worksheet FilePath="worksheets/fallback.xml" /></Map>
  </Branch>
</Switch>
```

`RunIntegration` runs another integration once for each incoming row. It supplies the
complete row to the child integration's first `MemoryProvider`; set `FromField` to supply
only a field value. A Power Fx table field is yielded by the memory provider as one child
row per table row. If the child has no memory provider, it runs normally and the passed
data is ignored.

```xml
<RunIntegration Id="notify" FilePath="integrations/notify.xml" FromField="Recipients" />
```

The CLI can generate a standalone HTML audit report without executing the integration:

```powershell
puppyworkbooks path/to/integration.xml --html-report path/to/audit-report.html
```

The report includes the ordered step configuration and worksheet definitions embedded in
the integration XML, records each source file's SHA-256 hash, and links referenced child
integrations in the same page. Common credential fields are redacted. Child integrations
are resolved relative to their parent file; missing or unspecified references are marked
in the report.
