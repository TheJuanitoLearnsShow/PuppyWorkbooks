import { IntegrationMockData } from "./integration-mock-data.js";
import { IntegrationRunClient } from "./integration-run-client.js";
import { IntegrationSchemaCatalog } from "./integration-schema-catalog.js";
import { IntegrationXmlDocument } from "./integration-xml-document.js";
const escapeHtml = (value) => value
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll("\"", "&quot;")
    .replaceAll("'", "&#39;");
class IntegrationEditorElement extends HTMLElement {
    integrationXml = new IntegrationXmlDocument();
    schemaCatalog = new IntegrationSchemaCatalog();
    mockData = new IntegrationMockData();
    runClient = new IntegrationRunClient();
    selectedIndex = -1;
    selectedTab = "options";
    mobileView = "list";
    mobileDraft = null;
    mobileDraftIndex = -1;
    isRunning = false;
    lastRun = null;
    runError = null;
    statusTimer;
    constructor() {
        super();
        this.addEventListener("click", (event) => void this.onClick(event));
        this.addEventListener("input", (event) => this.onInput(event));
        this.addEventListener("change", (event) => void this.onChange(event));
        this.addEventListener("pointerdown", (event) => this.onSplitterPointerDown(event));
    }
    connectedCallback() {
        this.renderShell();
        this.createNewDocument();
        void this.loadSchema();
    }
    renderShell() {
        this.innerHTML = `
      <div class="app-shell integration-app-shell">
        <header class="app-header">
          <div class="brand" aria-label="PuppyWorkbooks Integration Studio">
            <div class="brand-mark" aria-hidden="true">pw</div>
            <div><p class="brand-title">PuppyWorkbooks</p><p class="brand-subtitle">Integration Studio</p></div>
          </div>
          <div class="workbook-name">
            <label for="integration-name">INTEGRATION</label>
            <input id="integration-name" aria-label="Integration name" maxlength="120" data-role="integration-name">
          </div>
          <div class="header-actions">
            <a class="button button-subtle integration-nav-link" href="/" aria-label="Open Worksheet Studio">Worksheet Studio</a>
            <button class="button" type="button" data-action="open">Open XML</button>
            <button class="button button-primary" type="button" data-action="save">Save XML</button>
            <input class="file-input" type="file" accept=".xml,application/xml,text/xml" data-role="xml-file">
          </div>
        </header>

        <div class="toolbar integration-toolbar" role="toolbar" aria-label="Integration actions">
          <div class="toolbar-group">
            <button class="button button-primary" type="button" data-action="run" ${this.isRunning ? "disabled" : ""}>${this.isRunning ? "Running…" : "▶ Run integration"}</button>
            <button class="button" type="button" data-action="new">New integration</button>
          </div>
          <div class="toolbar-group integration-step-tools">
            <select aria-label="New step type" data-role="step-type"><option value="">Add a step…</option></select>
            <button class="button" type="button" data-action="add-step">＋ Add step</button>
            <button class="button button-subtle button-danger" type="button" data-action="delete-step" ${this.selectedIndex < 0 ? "disabled" : ""}>Delete step</button>
          </div>
        </div>

        <div class="integration-workspace">
          <aside class="integration-sidebar" aria-label="Integration steps">
            <div class="sidebar-heading">
              <div><p class="eyebrow">PIPELINE</p><h2>Steps</h2></div>
              <span class="cell-count" data-role="step-count">0</span>
            </div>
            <div class="integration-step-list" data-role="step-list"></div>
            <p class="integration-sidebar-hint">Steps run in order. Select one to configure its options, notes, and test data.</p>
          </aside>
          <div class="splitter integration-splitter" role="separator" tabindex="0" aria-label="Resize step list" aria-orientation="vertical" aria-valuemin="210" aria-valuemax="460" aria-valuenow="290"></div>
          <main class="integration-right" aria-label="Integration editor and execution">
            <section class="integration-editor-panel">
              <header class="integration-editor-header">
                <div class="integration-editor-title">
                  <p class="eyebrow" data-role="editor-eyebrow">INTEGRATION SETTINGS</p>
                  <h1 data-role="editor-heading">Integration overview</h1>
                </div>
                <nav class="integration-tabs" aria-label="Editor views">
                  <button class="integration-tab" type="button" data-action="tab" data-tab="options">Options</button>
                  <button class="integration-tab" type="button" data-action="tab" data-tab="mocks">Mock data</button>
                  <button class="integration-tab" type="button" data-action="tab" data-tab="xml">Advanced XML</button>
                </nav>
              </header>
              <div class="integration-screens">
                <section class="integration-screen" data-screen="options" data-role="step-options"></section>
                <section class="integration-screen" data-screen="mocks" data-role="mock-view"></section>
                <section class="integration-screen" data-screen="xml" data-role="advanced-view"></section>
              </div>
              <footer class="integration-mobile-actions">
                <button class="button" type="button" data-action="mobile-cancel">Cancel</button>
                <button class="button button-primary" type="button" data-action="mobile-save">Save &amp; return</button>
              </footer>
            </section>

            <section class="integration-run-panel" aria-labelledby="integration-run-heading">
              <div class="integration-run-header">
                <div><p class="eyebrow">EXECUTION</p><h2 id="integration-run-heading">Run options &amp; results</h2></div>
                <div class="integration-run-settings">
                  <label class="integration-run-field">Mock steps
                    <input type="text" data-role="mock-steps" value="ALL" aria-label="Mock all steps or enter comma-separated step IDs">
                  </label>
                  <label class="integration-run-field">Scenario
                    <input type="text" data-role="scenario" placeholder="Optional scenario name" aria-label="Mock scenario">
                  </label>
                  <label class="check-option"><input type="checkbox" data-role="debug"> Debug trace</label>
                </div>
              </div>
              <details class="integration-input-data">
                <summary>Optional input record</summary>
                <label class="field"><span>JSON object passed to the first MemoryInput</span>
                  <textarea data-role="input-data" spellcheck="false" placeholder='{"OrderId": 42}'></textarea>
                </label>
              </details>
              <div class="integration-run-result" data-role="run-result" aria-live="polite">
                <p class="result-placeholder">Run with mock data first to keep file, database, and HTTP outputs isolated.</p>
              </div>
            </section>
          </main>
        </div>
        <div class="status-message" data-role="status" data-visible="false" role="status" aria-live="polite"></div>
      </div>`;
        this.dataset.mobileView = this.mobileView;
        this.renderStepTypeOptions();
        this.renderDocument();
    }
    async loadSchema() {
        try {
            await this.schemaCatalog.load();
            this.renderStepTypeOptions();
            this.renderDocument();
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    renderStepTypeOptions() {
        const select = this.querySelector('[data-role="step-type"]');
        if (!select)
            return;
        const selected = select.value;
        select.innerHTML = `<option value="">Add a step…</option>${this.schemaCatalog.stepNames.map((step) => `<option value="${escapeHtml(step.name)}" title="${escapeHtml(step.documentation)}">${escapeHtml(step.name)}</option>`).join("")}`;
        select.value = selected;
    }
    createNewDocument() {
        this.integrationXml.createNew();
        this.selectedIndex = -1;
        this.selectedTab = "options";
        this.mobileView = "list";
        this.mobileDraft = null;
        this.lastRun = null;
        this.runError = null;
    }
    get root() {
        return this.integrationXml.root;
    }
    get xmlDocument() {
        return this.integrationXml.document;
    }
    get stepsContainer() {
        return this.integrationXml.stepsContainer;
    }
    get stepElements() {
        return this.integrationXml.steps;
    }
    get selectedStep() {
        return this.stepElements[this.selectedIndex] ?? null;
    }
    renderDocument() {
        this.dataset.mobileView = this.mobileView;
        const deleteButton = this.querySelector('[data-action="delete-step"]');
        if (deleteButton)
            deleteButton.disabled = this.selectedStep === null;
        const nameInput = this.querySelector('[data-role="integration-name"]');
        if (nameInput && document.activeElement !== nameInput)
            nameInput.value = this.root?.getAttribute("Name") ?? "";
        this.renderStepList();
        this.renderEditorViews();
        this.renderRunResult();
        this.updateTabState();
    }
    renderStepList() {
        const list = this.querySelector('[data-role="step-list"]');
        const count = this.querySelector('[data-role="step-count"]');
        if (!list)
            return;
        const steps = this.stepElements;
        if (count)
            count.textContent = String(steps.length);
        list.innerHTML = steps.length === 0
            ? `<div class="integration-empty-list"><span class="integration-empty-icon">＋</span><strong>No steps yet</strong><span>Add an input to begin your pipeline.</span></div>`
            : steps.map((step, index) => {
                const id = step.getAttribute("Id") || `${step.localName} ${index + 1}`;
                const comment = this.integrationXml.stepComment(step);
                return `<div class="integration-step-row">
          <button class="integration-step-item" type="button" data-action="select-step" data-index="${index}" aria-current="${index === this.selectedIndex}">
            <span class="cell-index">${String(index + 1).padStart(2, "0")}</span>
            <span class="cell-labels"><span class="cell-name">${escapeHtml(id)}</span><span class="cell-formula">${escapeHtml(step.localName)}${comment ? ` · ${escapeHtml(comment)}` : ""}</span></span>
          </button>
          <div class="integration-step-order">
            <button type="button" data-action="move-step" data-index="${index}" data-direction="-1" aria-label="Move ${escapeHtml(id)} up" ${index === 0 ? "disabled" : ""}>↑</button>
            <button type="button" data-action="move-step" data-index="${index}" data-direction="1" aria-label="Move ${escapeHtml(id)} down" ${index === steps.length - 1 ? "disabled" : ""}>↓</button>
          </div>
        </div>`;
            }).join("");
    }
    renderEditorViews() {
        const step = this.selectedStep;
        const heading = this.querySelector('[data-role="editor-heading"]');
        const eyebrow = this.querySelector('[data-role="editor-eyebrow"]');
        if (heading)
            heading.textContent = step ? `${step.getAttribute("Id") || step.localName} settings` : "Integration overview";
        if (eyebrow)
            eyebrow.textContent = step ? `${step.localName} STEP` : "INTEGRATION SETTINGS";
        const options = this.querySelector('[data-role="step-options"]');
        const mocks = this.querySelector('[data-role="mock-view"]');
        const advanced = this.querySelector('[data-role="advanced-view"]');
        if (options)
            options.innerHTML = step ? this.renderStepOptions(step) : this.renderIntegrationOptions();
        if (mocks)
            mocks.innerHTML = step ? this.renderMockEditor(step) : this.renderNoMockStep();
        if (advanced)
            advanced.innerHTML = this.renderAdvancedEditor(step);
    }
    renderIntegrationOptions() {
        return `<div class="integration-form">
      <div class="integration-section-intro"><span class="integration-section-icon">⌂</span><div><h2>Integration overview</h2><p>Name, purpose, and execution settings for this pipeline.</p></div></div>
      <label class="field"><span>Integration comments</span><textarea data-role="integration-comments" placeholder="Describe what this integration does, its inputs, or any operational notes.">${escapeHtml(this.root?.querySelector(":scope > Comments")?.textContent ?? "")}</textarea></label>
      <div class="integration-info-card"><strong>Schema-aware editing</strong><p>Step option fields are generated from the Integration XSD. Complex child content remains available in Advanced XML and is preserved when untouched.</p></div>
    </div>`;
    }
    renderStepOptions(step) {
        const descriptor = this.schemaCatalog.getDescriptor(step.localName);
        const fields = descriptor?.fields ?? [];
        const fieldHtml = fields.map((field) => this.renderField(step, field)).join("");
        const comment = this.integrationXml.stepComment(step);
        return `<div class="integration-form">
      <div class="integration-section-intro"><span class="integration-section-icon">${escapeHtml(step.localName.slice(0, 1))}</span><div><h2>${escapeHtml(step.localName)} options</h2><p>${escapeHtml(descriptor?.documentation || "Configure this pipeline step.")}</p></div></div>
      <label class="field"><span>Step comments</span><textarea data-role="step-comment" placeholder="Add a note for the next person editing this pipeline.">${escapeHtml(comment)}</textarea><small>Saved as an XML comment immediately before this step.</small></label>
      ${fields.length ? `<div class="integration-field-grid">${fieldHtml}</div>` : `<div class="integration-info-card"><strong>No simple options are defined for this step.</strong><p>Use Advanced XML for nested worksheets, branches, and provider-specific child content.</p></div>`}
    </div>`;
    }
    renderField(step, field) {
        const value = field.kind === "attribute"
            ? step.getAttribute(field.name) ?? ""
            : Array.from(step.children).find((child) => child.localName === field.name)?.textContent ?? "";
        const options = field.options;
        const isBoolean = field.typeName === "boolean";
        const useTextarea = field.kind === "element" || ["Query", "InitialStateJson", "Expression"].includes(field.name);
        const metadata = `data-step-field="${escapeHtml(field.name)}" data-field-kind="${field.kind}"`;
        let input;
        if (options.length > 0 || isBoolean) {
            const choices = isBoolean ? ["true", "false"] : options;
            const currentChoice = value && !choices.includes(value) ? `<option value="${escapeHtml(value)}" selected>${escapeHtml(value)} (existing value)</option>` : "";
            input = `<select ${metadata} aria-label="${escapeHtml(field.name)}"><option value="">${field.required ? "Choose a value…" : "Not set"}</option>${currentChoice}${choices.map((choice) => `<option value="${escapeHtml(choice)}" ${value === choice ? "selected" : ""}>${escapeHtml(choice)}</option>`).join("")}</select>`;
        }
        else if (useTextarea) {
            input = `<textarea ${metadata} aria-label="${escapeHtml(field.name)}" placeholder="${field.required ? "Required" : "Optional"}">${escapeHtml(value)}</textarea>`;
        }
        else {
            const numeric = ["int", "integer", "decimal", "float", "double", "long"].includes(field.typeName);
            input = `<input ${metadata} aria-label="${escapeHtml(field.name)}" type="${numeric ? "number" : "text"}" ${numeric ? "step=\"any\"" : ""} value="${escapeHtml(value)}" placeholder="${field.required ? "Required" : "Optional"}">`;
        }
        return `<label class="field integration-schema-field"><span>${escapeHtml(field.name)}${field.required ? " · required" : ""}</span>${input}${field.documentation ? `<small>${escapeHtml(field.documentation)}</small>` : ""}</label>`;
    }
    renderMockEditor(step) {
        const sources = this.mockData.sources(step);
        const cards = sources.map(({ element, container }, index) => {
            const name = element.getAttribute("Name") ?? "";
            const filePath = element.getAttribute("FilePath") ?? "";
            return `<article class="mock-source-card" data-mock-index="${index}">
        <header><div><p class="eyebrow">${container ? "NAMED SCENARIO" : "INLINE MOCK"}</p><h3>${escapeHtml(name || element.localName)}</h3></div>
          <button class="button button-compact button-danger" type="button" data-action="remove-mock" data-mock-index="${index}">Remove</button></header>
        <div class="integration-field-grid mock-source-fields">
          <label class="field"><span>Scenario name</span><input type="text" data-mock-attribute="Name" data-mock-index="${index}" value="${escapeHtml(name)}" placeholder="Default"></label>
          <label class="field"><span>File path</span><input type="text" data-mock-attribute="FilePath" data-mock-index="${index}" value="${escapeHtml(filePath)}" placeholder="Optional path relative to the integration file"></label>
        </div>
        <label class="field"><span>Inline mock content</span><textarea class="mock-content-editor" data-mock-content data-mock-index="${index}" spellcheck="false" placeholder="CSV rows or JSON response content">${escapeHtml(element.textContent ?? "")}</textarea></label>
      </article>`;
        }).join("");
        return `<div class="integration-form mock-editor-form">
      <div class="integration-section-intro"><span class="integration-section-icon">✳</span><div><h2>Mock data</h2><p>Exercise this step without contacting real files, services, or output destinations.</p></div></div>
      ${cards || `<div class="integration-empty-mocks"><strong>No mock data configured</strong><span>Add a named scenario or paste inline CSV/JSON below.</span></div>`}
      <div class="mock-editor-actions"><button class="button button-primary" type="button" data-action="add-mock">＋ Add mock scenario</button><span>Named scenarios are selected using the run options.</span></div>
    </div>`;
    }
    renderNoMockStep() {
        return `<div class="integration-form"><div class="integration-empty-mocks"><strong>Select a pipeline step</strong><span>Choose an input or output step to edit its mock data.</span></div></div>`;
    }
    renderAdvancedEditor(step) {
        if (step) {
            return `<div class="integration-form integration-xml-form">
        <div class="integration-section-intro"><span class="integration-section-icon">&lt;/&gt;</span><div><h2>Nested step XML</h2><p>Edit complex content such as worksheets, switch branches, SQL parameters, and unrepresented provider options.</p></div></div>
        <div class="integration-warning"><strong>Advanced edit</strong><span>Only the selected step’s child XML is replaced; its options, comments, and position stay in place.</span></div>
        <label class="field"><span>Child XML</span><textarea class="integration-xml-editor" data-role="step-xml" spellcheck="false">${escapeHtml(this.integrationXml.innerXml(step))}</textarea></label>
        <button class="button button-primary" type="button" data-action="apply-step-xml">Apply nested XML</button>
      </div>`;
        }
        return `<div class="integration-form integration-xml-form">
      <div class="integration-section-intro"><span class="integration-section-icon">&lt;/&gt;</span><div><h2>HTTP &amp; secret configuration</h2><p>Edit integration-level HTTP configurations, secret definitions, and any unrecognized root elements.</p></div></div>
      <div class="integration-warning"><strong>Keep credentials out of shared XML.</strong><span>Use environment, Windows Credential Manager, or Key Vault references; never paste production secrets into a fixture.</span></div>
      <label class="field"><span>Root configuration elements</span><textarea class="integration-xml-editor" data-role="root-xml" spellcheck="false">${escapeHtml(this.integrationXml.rootAdvancedXml())}</textarea></label>
      <button class="button button-primary" type="button" data-action="apply-root-xml">Apply root configuration</button>
    </div>`;
    }
    async onClick(event) {
        const target = event.target;
        if (!(target instanceof HTMLElement))
            return;
        const button = target.closest("[data-action]");
        if (!button || button instanceof HTMLButtonElement && button.disabled)
            return;
        const action = button.dataset.action;
        switch (action) {
            case "open":
                this.querySelector('[data-role="xml-file"]')?.click();
                break;
            case "save":
                this.downloadXml();
                break;
            case "new":
                if (window.confirm("Start a new integration? Unsaved edits in this page will be replaced.")) {
                    this.createNewDocument();
                    this.renderDocument();
                }
                break;
            case "run":
                await this.runIntegration();
                break;
            case "add-step":
                this.addStep();
                break;
            case "delete-step":
                this.deleteStep();
                break;
            case "select-step":
                this.selectStep(Number(button.dataset.index));
                break;
            case "move-step":
                this.moveStep(Number(button.dataset.index), Number(button.dataset.direction));
                break;
            case "tab":
                this.selectTab(button.dataset.tab);
                break;
            case "mobile-save":
                this.finishMobileEdit(true);
                break;
            case "mobile-cancel":
                this.finishMobileEdit(false);
                break;
            case "add-mock":
                this.addMockScenario();
                break;
            case "remove-mock":
                this.removeMock(Number(button.dataset.mockIndex));
                break;
            case "apply-step-xml":
                this.applyStepXml();
                break;
            case "apply-root-xml":
                this.applyRootXml();
                break;
        }
    }
    onInput(event) {
        const target = event.target;
        if (!(target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement))
            return;
        if (target.dataset.role === "integration-name") {
            this.root?.setAttribute("Name", target.value);
            return;
        }
        if (target.dataset.role === "integration-comments") {
            this.integrationXml.setRootComments(target.value);
            return;
        }
        if (target.dataset.role === "step-comment") {
            if (this.selectedStep)
                this.integrationXml.setStepComment(this.selectedStep, target.value);
            return;
        }
        const fieldName = target.dataset.stepField;
        if (fieldName && this.selectedStep) {
            if (target.dataset.fieldKind === "attribute") {
                if (target.value)
                    this.selectedStep.setAttribute(fieldName, target.value);
                else
                    this.selectedStep.removeAttribute(fieldName);
            }
            else {
                this.integrationXml.setSimpleChild(this.selectedStep, fieldName, target.value);
            }
            if (fieldName === "Id")
                this.renderStepList();
            return;
        }
        const mockIndex = Number(target.dataset.mockIndex);
        if (target.hasAttribute("data-mock-attribute") && this.selectedStep) {
            const source = this.mockData.sources(this.selectedStep)[mockIndex]?.element;
            const attribute = target.dataset.mockAttribute;
            if (source && attribute) {
                if (target.value)
                    source.setAttribute(attribute, target.value);
                else
                    source.removeAttribute(attribute);
            }
            return;
        }
        if (target.hasAttribute("data-mock-content") && this.selectedStep) {
            const source = this.mockData.sources(this.selectedStep)[mockIndex]?.element;
            if (source)
                source.textContent = target.value;
        }
    }
    async onChange(event) {
        const target = event.target;
        if (!(target instanceof HTMLInputElement))
            return;
        if (target.dataset.role !== "xml-file")
            return;
        const file = target.files?.[0];
        target.value = "";
        if (!file)
            return;
        try {
            this.loadXml(await file.text());
            this.showStatus(`Opened ${file.name}.`);
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    addStep() {
        const select = this.querySelector('[data-role="step-type"]');
        const typeName = select?.value;
        if (!typeName || !this.xmlDocument) {
            this.showStatus("Choose a step type first.", "error");
            return;
        }
        const mobileSnapshot = this.isMobile() ? this.integrationXml.serialize() : null;
        const container = this.integrationXml.ensureSteps();
        if (!container)
            return;
        const step = this.xmlDocument.createElementNS(this.root?.namespaceURI ?? null, typeName);
        const idField = this.schemaCatalog.getDescriptor(typeName)?.fields.find((field) => field.kind === "attribute" && field.name === "Id");
        if (idField)
            step.setAttribute("Id", `${typeName.charAt(0).toLowerCase()}${typeName.slice(1)}${this.stepElements.length + 1}`);
        container.appendChild(step);
        this.selectedIndex = this.stepElements.length - 1;
        this.selectedTab = "options";
        this.mobileDraft = mobileSnapshot;
        this.mobileDraftIndex = this.selectedIndex;
        if (this.isMobile())
            this.mobileView = "editor";
        if (select)
            select.value = "";
        this.renderDocument();
    }
    selectStep(index) {
        if (index < 0 || index >= this.stepElements.length)
            return;
        if (this.isMobile()) {
            this.mobileDraft = this.integrationXml.serialize();
            this.mobileDraftIndex = index;
            this.mobileView = "editor";
        }
        this.selectedIndex = index;
        this.selectedTab = "options";
        this.renderDocument();
    }
    deleteStep() {
        const step = this.selectedStep;
        if (!step)
            return;
        this.integrationXml.getAssociatedComment(step)?.parentNode?.removeChild(this.integrationXml.getAssociatedComment(step));
        step.parentNode?.removeChild(step);
        this.selectedIndex = Math.min(this.selectedIndex, this.stepElements.length - 1);
        this.mobileDraft = null;
        this.renderDocument();
    }
    moveStep(index, direction) {
        const steps = this.stepElements;
        const nextIndex = index + direction;
        if (index < 0 || nextIndex < 0 || nextIndex >= steps.length)
            return;
        const source = steps[index];
        const destination = steps[nextIndex];
        const sourceComment = this.integrationXml.getAssociatedComment(source);
        const destinationComment = this.integrationXml.getAssociatedComment(destination);
        const insertionPoint = destinationComment ?? destination;
        if (sourceComment)
            source.parentNode?.insertBefore(sourceComment, insertionPoint);
        source.parentNode?.insertBefore(source, insertionPoint);
        this.selectedIndex = nextIndex;
        this.renderDocument();
    }
    selectTab(tab) {
        if (!["options", "mocks", "xml"].includes(tab))
            return;
        this.selectedTab = tab;
        if (this.isMobile())
            this.mobileView = tab === "options" ? "editor" : tab;
        this.updateTabState();
        if (tab === "options")
            this.renderEditorViews();
    }
    updateTabState() {
        this.dataset.mobileView = this.mobileView;
        this.querySelectorAll(".integration-tab").forEach((tab) => {
            tab.setAttribute("aria-current", String(tab.dataset.tab === this.selectedTab));
        });
        this.querySelectorAll(".integration-screen").forEach((screen) => {
            screen.dataset.active = String(screen.dataset.screen === this.selectedTab);
        });
    }
    finishMobileEdit(save) {
        if (!this.isMobile())
            return;
        if (!save && this.mobileDraft) {
            this.loadXml(this.mobileDraft, false);
            this.selectedIndex = Math.min(this.mobileDraftIndex, this.stepElements.length - 1);
        }
        this.mobileDraft = null;
        this.mobileView = "list";
        this.selectedTab = "options";
        this.renderDocument();
    }
    addMockScenario() {
        const step = this.selectedStep;
        const xmlDocument = this.xmlDocument;
        if (!step || !xmlDocument)
            return;
        this.mockData.addScenario(xmlDocument, step);
        this.selectedTab = "mocks";
        if (this.isMobile())
            this.mobileView = "mocks";
        this.renderDocument();
    }
    removeMock(index) {
        const step = this.selectedStep;
        if (!step)
            return;
        this.mockData.removeScenario(step, index);
        this.renderDocument();
    }
    applyStepXml() {
        const step = this.selectedStep;
        const editor = this.querySelector('[data-role="step-xml"]');
        if (!step || !editor || !this.xmlDocument)
            return;
        try {
            this.integrationXml.applyStepXml(step, editor.value);
            this.renderDocument();
            this.showStatus("Nested step XML applied.");
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    applyRootXml() {
        const editor = this.querySelector('[data-role="root-xml"]');
        if (!editor || !this.xmlDocument || !this.root)
            return;
        try {
            this.integrationXml.applyRootXml(editor.value);
            this.renderDocument();
            this.showStatus("Root configuration applied.");
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    async runIntegration() {
        if (!this.xmlDocument || this.isRunning)
            return;
        const mockSteps = this.querySelector('[data-role="mock-steps"]')?.value.trim() || "ALL";
        const scenario = this.querySelector('[data-role="scenario"]')?.value.trim() || null;
        const inputData = this.querySelector('[data-role="input-data"]')?.value.trim() || null;
        if (inputData) {
            try {
                const parsed = JSON.parse(inputData);
                if (!parsed || typeof parsed !== "object" || Array.isArray(parsed))
                    throw new Error("Input data must be a JSON object.");
            }
            catch (error) {
                this.showStatus(this.errorMessage(error), "error");
                return;
            }
        }
        this.isRunning = true;
        this.runError = null;
        this.renderRunResult();
        const runButton = this.querySelector('[data-action="run"]');
        if (runButton) {
            runButton.disabled = true;
            runButton.textContent = "Running…";
        }
        try {
            this.lastRun = await this.runClient.run({
                xml: this.integrationXml.serialize(),
                useMockDataForSteps: mockSteps,
                scenario,
                debug: this.querySelector('[data-role="debug"]')?.checked ?? false,
                inputDataJson: inputData
            });
            this.runError = null;
            if (this.isMobile())
                this.mobileView = "editor";
            this.showStatus("Integration run completed.");
        }
        catch (error) {
            this.lastRun = null;
            this.runError = this.errorMessage(error);
            this.showStatus(this.runError, "error");
            if (this.isMobile())
                this.mobileView = "editor";
        }
        finally {
            this.isRunning = false;
            if (runButton) {
                runButton.disabled = false;
                runButton.textContent = "▶ Run integration";
            }
            this.renderDocument();
        }
    }
    renderRunResult() {
        const result = this.querySelector('[data-role="run-result"]');
        if (!result)
            return;
        if (this.isRunning) {
            result.innerHTML = `<p class="result-placeholder">Running this pipeline…</p>`;
            return;
        }
        if (this.runError) {
            result.innerHTML = `<div class="integration-run-error"><strong>Run failed</strong><pre>${escapeHtml(this.runError)}</pre></div>`;
            return;
        }
        if (!this.lastRun) {
            result.innerHTML = `<p class="result-placeholder">Run with mock data first to keep file, database, and HTTP outputs isolated.</p>`;
            return;
        }
        const details = JSON.stringify({ finalState: this.lastRun.finalState, outputRecords: this.lastRun.outputRecords, debugData: this.lastRun.debugData }, null, 2);
        result.innerHTML = `<div class="integration-run-summary">
      <span><strong>${this.lastRun.read}</strong> read</span><span><strong>${this.lastRun.written}</strong> written</span><span><strong>${this.lastRun.excluded}</strong> excluded</span>
      <span class="integration-run-status">Completed</span>
    </div><details class="integration-run-details"><summary>Final record, output records &amp; debug trace</summary><pre>${escapeHtml(details)}</pre></details>`;
    }
    loadXml(xml, resetMobile = true) {
        this.integrationXml.load(xml);
        this.selectedIndex = this.stepElements.length > 0 ? 0 : -1;
        this.selectedTab = "options";
        if (resetMobile)
            this.mobileView = "list";
        this.mobileDraft = null;
        this.lastRun = null;
        this.runError = null;
        this.renderDocument();
    }
    downloadXml() {
        const name = this.root?.getAttribute("Name") || "integration";
        const blob = new Blob([this.integrationXml.serialize()], { type: "application/xml;charset=utf-8" });
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        link.download = `${this.safeFileName(name)}.xml`;
        link.click();
        window.setTimeout(() => URL.revokeObjectURL(url), 0);
        this.showStatus("Integration XML downloaded.");
    }
    isMobile() {
        return window.matchMedia("(max-width: 700px)").matches;
    }
    onSplitterPointerDown(event) {
        const target = event.target;
        if (!(target instanceof HTMLElement) || !target.classList.contains("integration-splitter") || this.isMobile())
            return;
        event.preventDefault();
        const startX = event.clientX;
        const startWidth = Number.parseInt(getComputedStyle(this).getPropertyValue("--integration-sidebar-width"), 10) || 290;
        const move = (moveEvent) => {
            const width = Math.max(210, Math.min(460, startWidth + moveEvent.clientX - startX));
            this.style.setProperty("--integration-sidebar-width", `${width}px`);
            target.setAttribute("aria-valuenow", String(Math.round(width)));
        };
        const stop = () => {
            window.removeEventListener("pointermove", move);
            window.removeEventListener("pointerup", stop);
            window.removeEventListener("pointercancel", stop);
        };
        window.addEventListener("pointermove", move);
        window.addEventListener("pointerup", stop);
        window.addEventListener("pointercancel", stop);
    }
    showStatus(message, kind = "success") {
        const status = this.querySelector('[data-role="status"]');
        if (!status)
            return;
        status.textContent = message;
        status.dataset.kind = kind;
        status.dataset.visible = "true";
        if (this.statusTimer)
            window.clearTimeout(this.statusTimer);
        this.statusTimer = window.setTimeout(() => { status.dataset.visible = "false"; }, 3500);
    }
    errorMessage(error) {
        return error instanceof Error ? error.message : "An unexpected error occurred.";
    }
    safeFileName(name) {
        const safe = name.trim().replace(/[<>:"/\\|?*\u0000-\u001f]/g, "-").replace(/[. ]+$/g, "");
        return safe || "integration";
    }
}
if (!customElements.get("integration-editor")) {
    customElements.define("integration-editor", IntegrationEditorElement);
}
