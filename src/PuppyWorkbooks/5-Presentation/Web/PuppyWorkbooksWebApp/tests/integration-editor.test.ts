import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { describe, it } from "node:test";
import { Window } from "happy-dom";
import { IntegrationMockData } from "../ClientApp/integration-mock-data.ts";
import { IntegrationRunClient } from "../ClientApp/integration-run-client.ts";
import { IntegrationSchemaCatalog } from "../ClientApp/integration-schema-catalog.ts";
import { IntegrationXmlDocument } from "../ClientApp/integration-xml-document.ts";

const browser = new Window();
Object.assign(globalThis, {
  DOMParser: browser.DOMParser,
  XMLSerializer: browser.XMLSerializer,
  Node: browser.Node,
  document: browser.document,
  window: browser,
  customElements: browser.customElements,
  Element: browser.Element,
  HTMLElement: browser.HTMLElement,
  HTMLInputElement: browser.HTMLInputElement,
  HTMLTextAreaElement: browser.HTMLTextAreaElement,
  HTMLSelectElement: browser.HTMLSelectElement,
  HTMLButtonElement: browser.HTMLButtonElement
});

const schema = `
<schema xmlns="http://www.w3.org/2001/XMLSchema" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:tns="urn:test" targetNamespace="urn:test">
  <simpleType name="Mode"><restriction base="xs:string"><enumeration value="Fast"/><enumeration value="Safe"/></restriction></simpleType>
  <complexType name="BaseStep">
    <sequence><element name="Shared" type="xs:string" minOccurs="0"/></sequence>
    <attribute name="Id" type="xs:string" use="required"/>
  </complexType>
  <complexType name="InputStep">
    <complexContent><extension base="tns:BaseStep">
      <sequence><element name="Mode" type="tns:Mode"/></sequence>
      <attribute name="FilePath" type="xs:string"/>
    </extension></complexContent>
  </complexType>
  <complexType name="StepsType"><choice><element name="CsvInput" type="tns:InputStep"><annotation><documentation>Read CSV rows</documentation></annotation></element></choice></complexType>
</schema>`;

const sharedSchema = readFileSync(new URL("../../../../3-Services/PuppyWorkbooks.Integration/Schemas/Integration.xsd", import.meta.url), "utf8");
// happy-dom does not resolve prefixed XML namespaces; preserve the real schema's content
// while expressing its schema elements using an equivalent default namespace.
const browserTestSchema = sharedSchema
  .replace(/(<\/?)(?:xs:)/g, "$1")
  .replace("<schema ", '<schema xmlns="http://www.w3.org/2001/XMLSchema" ');

describe("IntegrationSchemaCatalog", () => {
  it("discovers step descriptors, inherited fields, documentation, and enumerations", () => {
    const parsedSchema = new DOMParser().parseFromString(schema, "application/xml");
    assert.equal(parsedSchema.getElementsByTagNameNS("http://www.w3.org/2001/XMLSchema", "complexType").length, 3);
    const catalog = new IntegrationSchemaCatalog();
    catalog.loadFromXml(schema);

    assert.deepEqual(catalog.stepNames.map((step) => step.name), ["CsvInput"]);
    assert.equal(catalog.stepNames[0].documentation, "Read CSV rows");
    const descriptor = catalog.getDescriptor("CsvInput");
    assert.ok(descriptor);
    assert.equal(descriptor.fields.find((field) => field.name === "Id")?.required, true);
    assert.equal(descriptor.fields.find((field) => field.name === "Shared")?.required, false);
    assert.deepEqual(descriptor.fields.find((field) => field.name === "Mode")?.options, ["Fast", "Safe"]);
    assert.equal(descriptor.fields.find((field) => field.name === "FilePath")?.kind, "attribute");
  });

  it("loads concrete provider choices from the shared integration schema", () => {
    const catalog = new IntegrationSchemaCatalog();
    catalog.loadFromXml(browserTestSchema);
    const names = catalog.stepNames.map((step) => step.name);

    for (const name of ["CsvInput", "CsvOutput", "SqlProvider", "HttpProvider", "MemoryProvider"]) {
      assert.ok(names.includes(name), `Missing ${name}; found: ${names.join(", ")}`);
    }
    assert.equal(names.includes("IOInput"), false);
    assert.equal(names.includes("IOOutput"), false);
    assert.doesNotMatch(sharedSchema, /name="(?:InputStepType|OutputStepType|InputKindType|OutputKindType)"/);
    const reduceFields = catalog.getDescriptor("Reduce")?.fields ?? [];
    assert.ok(reduceFields.some((field) => field.name === "GroupByField" && field.kind === "attribute"));
    assert.equal(reduceFields.some((field) => field.name === "GroupBy"), false);
  });
});

describe("IntegrationXmlDocument", () => {
  it("edits step comments and namespace-aware fragments without dropping other XML", () => {
    const xml = new IntegrationXmlDocument();
    xml.load(`<Integration xmlns="urn:integration" xmlns:ext="urn:extension" Name="Sample"><Comments>Purpose</Comments><Steps><!-- Existing note --><CsvInput Id="input1"><Path>old.csv</Path></CsvInput></Steps><ext:Configuration><ext:Value>before</ext:Value></ext:Configuration></Integration>`);
    const step = xml.steps[0];

    assert.equal(xml.stepComment(step), "Existing note");
    xml.setStepComment(step, "New -- note");
    xml.applyStepXml(step, `<ext:Payload>updated</ext:Payload>`);
    xml.applyRootXml(`<ext:Configuration><ext:Value>after</ext:Value></ext:Configuration>`);

    const saved = new DOMParser().parseFromString(xml.serialize(), "application/xml");
    assert.equal(saved.querySelector("Comments")?.textContent, "Purpose");
    assert.equal(saved.getElementsByTagNameNS("urn:integration", "CsvInput").length, 1);
    assert.equal(saved.getElementsByTagNameNS("urn:extension", "Payload")[0].textContent, "updated");
    assert.equal(saved.getElementsByTagNameNS("urn:extension", "Value")[0].textContent, "after");
    assert.equal(xml.stepComment(xml.steps[0]), "New — note");
  });

  it("ensures missing step containers and rejects non-integration roots", () => {
    const xml = new IntegrationXmlDocument();
    xml.load(`<Integration xmlns="urn:integration"><Comments>Only comments</Comments></Integration>`);
    assert.equal(xml.stepsContainer?.namespaceURI, "urn:integration");
    assert.throws(() => xml.load(`<Workbook/>`), /Integration root element/);
  });
});

describe("IntegrationMockData", () => {
  it("lists legacy and container sources and removes only the requested scenario", () => {
    const xml = new IntegrationXmlDocument();
    const document = xml.load(`<Integration><Steps><CsvInput><MockData Name="Legacy"/><MockCsv Name="LegacyCsv"/><MockDataSources><MockData Name="Named"/></MockDataSources></CsvInput></Steps></Integration>`);
    const step = xml.steps[0];
    const mockData = new IntegrationMockData();

    assert.deepEqual(mockData.sources(step).map((source) => source.element.getAttribute("Name")), ["Legacy", "LegacyCsv", "Named"]);
    const scenario = mockData.addScenario(document, step);
    assert.equal(scenario.getAttribute("Name"), "Scenario4");
    mockData.removeScenario(step, 0);
    assert.deepEqual(mockData.sources(step).map((source) => source.element.getAttribute("Name")), ["LegacyCsv", "Named", "Scenario4"]);
    mockData.removeScenario(step, 2);
    assert.equal(Array.from(step.children).some((child) => child.localName === "MockDataSources"), true);
  });
});

describe("IntegrationRunClient", () => {
  it("posts the supplied run options and returns the execution result", async () => {
    const result = { read: 2, written: 1, excluded: 0, outputRecords: [{ Value: 5 }], finalState: null, debugData: [] };
    let requestUrl = "";
    let requestInit: RequestInit | undefined;
    const client = new IntegrationRunClient(async (input, init) => {
      requestUrl = String(input);
      requestInit = init;
      return Response.json(result);
    });
    const payload = { xml: "<Integration/>", useMockDataForSteps: "input1", scenario: "Small", debug: true, inputDataJson: "{\"Value\":5}" };

    assert.deepEqual(await client.run(payload), result);
    assert.equal(requestUrl, "/api/integrations/run");
    assert.equal(requestInit?.method, "POST");
    assert.equal((JSON.parse(String(requestInit?.body)) as typeof payload).scenario, "Small");
  });

  it("surfaces server errors and falls back to the HTTP status when the body is not JSON", async () => {
    const errorClient = new IntegrationRunClient(async () => Response.json({ error: "Invalid integration XML." }, { status: 400 }));
    const statusClient = new IntegrationRunClient(async () => new Response("not json", { status: 502 }));
    const payload = { xml: "<Integration/>", useMockDataForSteps: "ALL", scenario: null, debug: false, inputDataJson: null };

    await assert.rejects(errorClient.run(payload), /Invalid integration XML/);
    await assert.rejects(statusClient.run(payload), /Request failed \(502\)/);
  });
});

describe("IntegrationEditorElement", () => {
  it("updates the delete button as steps are selected, deleted, and loaded", async () => {
    const originalFetch = globalThis.fetch;
    globalThis.fetch = async () => new Response(browserTestSchema, { headers: { "Content-Type": "application/xml" } });
    let editor: HTMLElement | null = null;
    try {
      await import("../ClientApp/integration-editor.ts");
      editor = document.createElement("integration-editor");
      document.body.appendChild(editor);
      await new Promise((resolve) => setTimeout(resolve, 0));

      const stepType = editor.querySelector<HTMLSelectElement>('[data-role="step-type"]');
      const deleteButton = editor.querySelector<HTMLButtonElement>('[data-action="delete-step"]');
      assert.ok(stepType?.querySelector('option[value="CsvInput"]'));
      assert.ok(stepType?.querySelector('option[value="SqlProvider"]'));
      assert.ok(stepType?.querySelector('option[value="CsvOutput"]'));
      assert.equal(stepType?.querySelectorAll('option[value="IOInput"], option[value="IOOutput"]').length, 0);
      assert.ok(deleteButton);
      assert.equal(deleteButton.disabled, true);
      stepType.value = "CsvInput";
      editor.querySelector<HTMLButtonElement>('[data-action="add-step"]')?.click();

      assert.equal(editor.querySelectorAll(".integration-step-item").length, 1);
      assert.match(editor.querySelector(".integration-step-item")?.textContent ?? "", /csvInput1/);
      assert.equal(deleteButton.disabled, false);

      stepType.value = "CsvInput";
      editor.querySelector<HTMLButtonElement>('[data-action="add-step"]')?.click();
      editor.querySelector<HTMLButtonElement>('[data-action="select-step"][data-index="0"]')?.click();
      assert.equal(deleteButton.disabled, false);

      deleteButton.click();
      assert.equal(editor.querySelectorAll(".integration-step-item").length, 1);
      assert.equal(deleteButton.disabled, false);
      deleteButton.click();
      assert.equal(editor.querySelectorAll(".integration-step-item").length, 0);
      assert.equal(deleteButton.disabled, true);

      const loadXml = (editor as unknown as { loadXml(xml: string): void }).loadXml.bind(editor);
      loadXml("<Integration><Steps><CsvInput Id=\"loaded\" /></Steps></Integration>");
      assert.equal(deleteButton.disabled, false);
      loadXml("<Integration><Steps /></Integration>");
      assert.equal(deleteButton.disabled, true);
    } finally {
      editor?.remove();
      globalThis.fetch = originalFetch;
    }
  });
});
