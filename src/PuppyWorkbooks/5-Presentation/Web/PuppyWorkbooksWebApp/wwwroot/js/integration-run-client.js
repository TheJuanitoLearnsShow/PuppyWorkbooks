export class IntegrationRunClient {
    request;
    constructor(request = fetch) {
        this.request = request;
    }
    async run(payload) {
        const response = await this.request("/api/integrations/run", {
            method: "POST",
            headers: { "Content-Type": "application/json", Accept: "application/json" },
            body: JSON.stringify(payload)
        });
        if (!response.ok) {
            let message = `Request failed (${response.status}).`;
            try {
                const body = await response.json();
                if (body.error)
                    message = body.error;
            }
            catch {
                // Keep the HTTP status when the server does not return a JSON error.
            }
            throw new Error(message);
        }
        return await response.json();
    }
}
