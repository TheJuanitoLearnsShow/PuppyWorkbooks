import type { IntegrationField, IntegrationStepDescriptor, IntegrationStepName } from "./integration-model.js";

const schemaNamespace = "http://www.w3.org/2001/XMLSchema";

export class IntegrationSchemaCatalog {
  private schemaDocument: XMLDocument | null = null;
  private stepNameValues: IntegrationStepName[] = [];
  private readonly descriptors = new Map<string, IntegrationStepDescriptor>();

  get stepNames(): readonly IntegrationStepName[] {
    return this.stepNameValues;
  }

  getDescriptor(name: string): IntegrationStepDescriptor | undefined {
    return this.descriptors.get(name);
  }

  async load(url = "/api/integrations/schema", request: typeof fetch = fetch): Promise<void> {
    const response = await request(url, { headers: { Accept: "application/xml,text/xml" } });
    if (!response.ok) throw new Error(`Could not load the integration schema (${response.status}).`);
    this.loadFromXml(await response.text());
  }

  loadFromXml(xml: string): void {
    const schema = new DOMParser().parseFromString(xml, "application/xml");
    if (schema.querySelector("parsererror")) throw new Error("The integration schema could not be parsed.");
    this.schemaDocument = schema;
    this.buildStepDescriptors();
  }

  private buildStepDescriptors(): void {
    const stepsType = this.globalSchemaType("StepsType", "complexType");
    const choice = stepsType ? this.schemaChild(stepsType, "choice") : null;
    if (!choice) {
      this.stepNameValues = [];
      this.descriptors.clear();
      return;
    }

    this.stepNameValues = Array.from(choice.children)
      .filter((element) => element.localName === "element")
      .map((element) => ({
        name: element.getAttribute("name") ?? "",
        typeName: this.localTypeName(element.getAttribute("type") ?? ""),
        documentation: this.documentation(element)
      }))
      .filter((item) => item.name.length > 0);

    this.descriptors.clear();
    for (const step of this.stepNameValues) {
      const fields: IntegrationField[] = [];
      this.collectTypeFields(step.typeName, fields, new Set<string>());
      const uniqueFields = fields.filter((field, index) =>
        fields.findIndex((other) => other.kind === field.kind && other.name === field.name) === index);
      this.descriptors.set(step.name, { ...step, fields: uniqueFields });
    }
  }

  private collectTypeFields(typeName: string, fields: IntegrationField[], visited: Set<string>): void {
    if (!typeName || visited.has(typeName)) return;
    visited.add(typeName);
    const type = this.globalSchemaType(typeName, "complexType");
    if (!type) return;

    const complexContent = this.schemaChild(type, "complexContent");
    const extension = complexContent ? this.schemaChild(complexContent, "extension") : null;
    const restriction = complexContent ? this.schemaChild(complexContent, "restriction") : null;
    const body = extension ?? restriction ?? type;
    const baseType = body.getAttribute("base");
    if (baseType) this.collectTypeFields(this.localTypeName(baseType), fields, visited);

    const collectElements = (container: Element): void => {
      for (const child of Array.from(container.children)) {
        if (["sequence", "choice", "all"].includes(child.localName)) {
          collectElements(child);
        } else if (child.localName === "element") {
          const name = child.getAttribute("name") ?? "";
          const childType = child.getAttribute("type") ?? "xs:string";
          if (name && this.isSimpleType(childType)) {
            fields.push({
              name,
              kind: "element",
              typeName: this.localTypeName(childType),
              options: this.enumerationValues(childType),
              documentation: this.documentation(child),
              required: child.getAttribute("minOccurs") !== "0"
            });
          }
        } else if (child.localName === "attribute") {
          const name = child.getAttribute("name") ?? "";
          const attributeType = child.getAttribute("type") ?? "xs:string";
          fields.push({
            name,
            kind: "attribute",
            typeName: this.localTypeName(attributeType),
            options: this.enumerationValues(attributeType),
            documentation: this.documentation(child),
            required: child.getAttribute("use") === "required"
          });
        }
      }
    };
    collectElements(body);
  }

  private isSimpleType(typeName: string): boolean {
    const localName = this.localTypeName(typeName);
    if (typeName.startsWith("xs:") || typeName.startsWith("xsd:")) return true;
    return this.globalSchemaType(localName, "simpleType") !== null;
  }

  private enumerationValues(typeName: string): string[] {
    const simpleType = this.globalSchemaType(this.localTypeName(typeName), "simpleType");
    if (!simpleType) return [];
    return Array.from(simpleType.getElementsByTagNameNS(schemaNamespace, "enumeration"))
      .map((value) => value.getAttribute("value") ?? "")
      .filter((value) => value.length > 0);
  }

  private globalSchemaType(name: string, kind: "complexType" | "simpleType"): Element | null {
    if (!this.schemaDocument) return null;
    return Array.from(this.schemaDocument.getElementsByTagNameNS(schemaNamespace, kind))
      .find((element) => element.getAttribute("name") === name) ?? null;
  }

  private schemaChild(element: Element, localName: string): Element | null {
    return Array.from(element.children).find((child) => child.localName === localName) ?? null;
  }

  private documentation(element: Element): string {
    const annotation = this.schemaChild(element, "annotation");
    const documentation = annotation ? this.schemaChild(annotation, "documentation") : null;
    return documentation?.textContent?.trim() ?? "";
  }

  private localTypeName(typeName: string): string {
    const separator = typeName.indexOf(":");
    return separator >= 0 ? typeName.slice(separator + 1) : typeName;
  }
}
