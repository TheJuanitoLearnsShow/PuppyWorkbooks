export class IntegrationMockData {
    sources(step) {
        const sources = [];
        for (const child of Array.from(step.children)) {
            if (child.localName === "MockDataSources") {
                for (const source of Array.from(child.children))
                    sources.push({ element: source, container: child });
            }
            else if (["MockData", "MockCsv"].includes(child.localName)) {
                sources.push({ element: child, container: null });
            }
        }
        return sources;
    }
    addScenario(document, step) {
        let container = Array.from(step.children).find((child) => child.localName === "MockDataSources");
        if (!container) {
            container = document.createElementNS(step.namespaceURI, "MockDataSources");
            step.appendChild(container);
        }
        const scenario = document.createElementNS(step.namespaceURI, "MockData");
        scenario.setAttribute("Name", `Scenario${this.sources(step).length + 1}`);
        scenario.textContent = "\n";
        container.appendChild(scenario);
        return scenario;
    }
    removeScenario(step, index) {
        const source = this.sources(step)[index];
        if (!source)
            return;
        source.element.parentNode?.removeChild(source.element);
        if (source.container && source.container.children.length === 0) {
            source.container.parentNode?.removeChild(source.container);
        }
    }
}
