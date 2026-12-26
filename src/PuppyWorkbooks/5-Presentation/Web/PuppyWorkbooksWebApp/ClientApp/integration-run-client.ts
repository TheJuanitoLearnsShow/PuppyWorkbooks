import type { IntegrationRunRequest, IntegrationRunResponse } from "./integration-model.js";

export class IntegrationRunClient {
  constructor(private readonly request: typeof fetch = fetch) { }

  async run(payload: IntegrationRunRequest): Promise<IntegrationRunResponse> {
    const response = await this.request("/api/integrations/run", {
      method: "POST",
      headers: { "Content-Type": "application/json", Accept: "application/json" },
      body: JSON.stringify(payload)
    });
    if (!response.ok) {
      let message = `Request failed (${response.status}).`;
      try {
        const body = await response.json() as { error?: string };
        if (body.error) message = body.error;
      } catch {
        // Keep the HTTP status when the server does not return a JSON error.
      }
      throw new Error(message);
    }
    return await response.json() as IntegrationRunResponse;
  }
}
