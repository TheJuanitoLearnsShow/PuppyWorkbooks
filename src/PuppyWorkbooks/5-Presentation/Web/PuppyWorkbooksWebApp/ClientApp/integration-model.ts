export type IntegrationField = {
  name: string;
  kind: "attribute" | "element";
  typeName: string;
  options: string[];
  documentation: string;
  required: boolean;
};

export type IntegrationStepName = {
  name: string;
  typeName: string;
  documentation: string;
};

export type IntegrationStepDescriptor = IntegrationStepName & {
  fields: IntegrationField[];
};

export type IntegrationRunResponse = {
  read: number;
  written: number;
  excluded: number;
  outputRecords: Record<string, unknown>[];
  finalState: Record<string, unknown> | null;
  debugData: unknown[] | null;
};

export type IntegrationRunRequest = {
  xml: string;
  useMockDataForSteps: string;
  scenario: string | null;
  debug: boolean;
  inputDataJson: string | null;
};

export type MockDataSource = {
  element: Element;
  container: Element | null;
};
