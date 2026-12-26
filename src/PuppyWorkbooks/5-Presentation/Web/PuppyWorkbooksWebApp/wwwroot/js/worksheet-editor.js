"use strict";
const newWorksheet = () => ({
    name: "Untitled worksheet",
    variables: {},
    cells: [],
    testScenarios: [],
});
class WorksheetEditorElement extends HTMLElement {
    worksheet = newWorksheet();
    selectedIndex = null;
    draft = null;
    draftIsDirty = false;
    mobileView = "list";
    testMode = false;
    selectedScenario = "";
    overrideJson = "{}";
    overridesOpen = false;
    isRunning = false;
    lastRun = null;
    runError = null;
    statusTimer;
    constructor() {
        super();
        this.addEventListener("click", (event) => void this.onClick(event));
        this.addEventListener("input", (event) => this.onInput(event));
        this.addEventListener("change", (event) => void this.onChange(event));
        this.addEventListener("keydown", (event) => this.onKeyDown(event));
        this.addEventListener("pointerdown", (event) => this.onSplitterPointerDown(event));
    }
    connectedCallback() {
        this.render();
    }
    render() {
        this.dataset.mobileView = this.mobileView;
        this.innerHTML = `
      <div class="app-shell">
        <header class="app-header">
          <div class="brand" aria-label="PuppyWorkbooks Worksheet Studio">
            <div class="brand-mark" aria-hidden="true">pw</div>
            <div><p class="brand-title">PuppyWorkbooks</p><p class="brand-subtitle">Worksheet Studio</p></div>
          </div>
          <div class="workbook-name">
            <label for="worksheet-name">WORKSHEET</label>
            <input id="worksheet-name" aria-label="Worksheet name" value="" maxlength="120">
          </div>
          <div class="header-actions">
            <a class="button button-subtle" href="/integrations">Integration Studio</a>
            <button class="button" type="button" data-action="open">Open XML</button>
            <button class="button button-primary" type="button" data-action="save">Save XML</button>
            <input class="file-input" type="file" accept=".xml,application/xml,text/xml" data-role="xml-file">
          </div>
        </header>

        <div class="toolbar" role="toolbar" aria-label="Worksheet actions">
          <div class="toolbar-group">
            <button class="button button-primary" type="button" data-action="run-all" ${this.isRunning ? "disabled" : ""}>${this.isRunning ? "Running…" : "▶ Run all"}</button>
            <button class="button" type="button" data-action="run-through" ${this.isRunning || this.testMode || this.selectedIndex === null ? "disabled" : ""}>Run through selected</button>
          </div>
          <div class="toolbar-group">
            <button class="button" type="button" data-action="add-cell">＋ Add cell</button>
            <button class="button button-subtle button-danger" type="button" data-action="delete-cell" ${this.selectedIndex === null ? "disabled" : ""}>Delete selected</button>
          </div>
        </div>

        <div class="workspace">
          <aside class="cell-sidebar" aria-label="Worksheet cells">
            <div class="sidebar-heading"><h2>Worksheet cells</h2><span class="cell-count">${this.worksheet.cells.length}</span></div>
            <div class="cell-list" data-role="cell-list"></div>
          </aside>
          <div class="splitter" role="separator" tabindex="0" aria-label="Resize cell list" aria-orientation="vertical" aria-valuemin="210" aria-valuemax="460" aria-valuenow="290"></div>
          <section class="editor-area" aria-label="Cell editor and run results">
            <article class="editor-panel" data-role="editor-panel"></article>
            <section class="run-panel" aria-labelledby="run-heading">
              <div class="run-panel-header">
                <h2 id="run-heading">Run options &amp; results</h2>
                <div class="run-settings">
                  <label class="check-option"><input type="checkbox" data-role="test-mode" ${this.testMode ? "checked" : ""}> Test scenarios</label>
                  <select data-role="scenario" aria-label="Test scenario"><option value="">All scenarios</option></select>
                  <button class="button button-compact" type="button" data-action="toggle-overrides">Input overrides</button>
                </div>
              </div>
              <div class="override-editor" data-role="override-editor" data-open="${this.overridesOpen}">
                <label class="override-label" for="input-overrides">JSON object with CLI-style input values (separate from saved worksheet variables)</label>
                <textarea id="input-overrides" data-role="override-json" spellcheck="false"></textarea>
                <div class="toolbar-group">
                  <button class="button button-compact" type="button" data-action="load-inputs">Load JSON</button>
                  <input class="file-input" type="file" accept=".json,application/json" data-role="input-file">
                </div>
              </div>
              <div class="result-area" data-role="result-area" aria-live="polite"></div>
            </section>
          </section>
        </div>
        <div class="status-message" data-role="status" data-visible="false" aria-live="polite"></div>
      </div>`;
        const nameInput = this.querySelector("#worksheet-name");
        if (nameInput)
            nameInput.value = this.worksheet.name;
        this.renderCells();
        this.renderEditor();
        this.renderScenarios();
        const overrideEditor = this.querySelector('[data-role="override-json"]');
        if (overrideEditor)
            overrideEditor.value = this.overrideJson;
        this.renderResults();
    }
    renderCells() {
        const list = this.querySelector('[data-role="cell-list"]');
        if (!list)
            return;
        if (this.worksheet.cells.length === 0) {
            const empty = document.createElement("p");
            empty.className = "empty-list";
            empty.textContent = "No cells yet. Add a cell to begin building your worksheet.";
            list.append(empty);
            return;
        }
        this.worksheet.cells.forEach((cell, index) => {
            const button = document.createElement("button");
            button.className = "cell-item";
            button.type = "button";
            button.dataset.action = "select-cell";
            button.dataset.index = String(index);
            button.setAttribute("aria-current", String(this.selectedIndex === index));
            const cellIndex = document.createElement("span");
            cellIndex.className = "cell-index";
            cellIndex.textContent = String(index + 1).padStart(2, "0");
            const labels = document.createElement("span");
            labels.className = "cell-labels";
            const name = document.createElement("span");
            name.className = "cell-name";
            name.textContent = cell.name || "Unnamed cell";
            const formula = document.createElement("span");
            formula.className = "cell-formula";
            formula.textContent = cell.formula || "No formula";
            labels.append(name, formula);
            button.append(cellIndex, labels);
            list.append(button);
        });
    }
    renderEditor() {
        const panel = this.querySelector('[data-role="editor-panel"]');
        if (!panel)
            return;
        if (!this.draft) {
            panel.innerHTML = `<div class="no-selection"><div class="empty-icon" aria-hidden="true">ƒx</div><h2>Select a formula cell</h2><p>Choose a cell from the list to edit its name, formula and comments. Run the entire worksheet or through the selected cell at any time.</p></div>`;
            return;
        }
        const isNew = this.selectedIndex === null;
        const number = isNew ? this.worksheet.cells.length + 1 : (this.selectedIndex ?? 0) + 1;
        panel.innerHTML = `
      <div class="editor-panel-header">
        <div class="editor-heading">
          <p class="eyebrow">${isNew ? "New formula entry" : `Cell ${String(number).padStart(2, "0")}`}</p>
          <h1>${isNew ? "Create a worksheet cell" : "Edit worksheet cell"}</h1>
          <p>Changes are staged until you save this cell.</p>
        </div>
        <div class="editor-actions">
          <button class="button button-compact mobile-only" type="button" data-action="cancel-cell">Cancel</button>
          <button class="button button-primary button-compact" type="button" data-action="save-cell">Save cell</button>
        </div>
      </div>
      <form class="editor-form" data-role="cell-form" autocomplete="off">
        <div class="field">
          <label for="cell-name">Cell name</label>
          <input id="cell-name" name="name" data-draft="name" maxlength="120" placeholder="e.g. Total" required>
        </div>
        <div class="field">
          <label for="cell-formula">Formula</label>
          <textarea id="cell-formula" class="formula-input" name="formula" data-draft="formula" placeholder="Enter a Power Fx expression without a leading equals sign"></textarea>
        </div>
        <div class="field">
          <label for="cell-comments">Comments <span style="font-weight:400;color:#71808e">(optional)</span></label>
          <textarea id="cell-comments" name="comments" data-draft="comments" placeholder="Describe what this formula does"></textarea>
        </div>
        <div class="editor-footer">
          <span class="brand-subtitle">Formulas use Power Fx syntax · no leading =</span>
          <button class="button button-compact" type="button" data-action="cancel-cell">Cancel</button>
        </div>
      </form>`;
        const name = panel.querySelector('[data-draft="name"]');
        const formula = panel.querySelector('[data-draft="formula"]');
        const comments = panel.querySelector('[data-draft="comments"]');
        if (name)
            name.value = this.draft.name;
        if (formula)
            formula.value = this.draft.formula;
        if (comments)
            comments.value = this.draft.comments;
        panel.querySelector("[data-role='cell-form']")?.addEventListener("submit", (event) => {
            event.preventDefault();
            this.saveCell();
        });
    }
    renderScenarios() {
        const select = this.querySelector('[data-role="scenario"]');
        if (!select)
            return;
        select.replaceChildren(new Option("All scenarios", ""));
        for (const scenario of this.worksheet.testScenarios) {
            select.add(new Option(scenario.name, scenario.name));
        }
        select.value = this.selectedScenario;
        select.disabled = this.worksheet.testScenarios.length === 0;
    }
    renderResults() {
        const area = this.querySelector('[data-role="result-area"]');
        if (!area)
            return;
        area.replaceChildren();
        if (this.runError) {
            const error = document.createElement("div");
            error.className = "result-summary scenario-fail";
            error.textContent = `Run failed: ${this.runError}`;
            area.append(error);
            return;
        }
        if (!this.lastRun) {
            const placeholder = document.createElement("div");
            placeholder.className = "result-placeholder";
            placeholder.textContent = "Run results will appear here.";
            area.append(placeholder);
            return;
        }
        if (this.lastRun.testMode) {
            const summary = document.createElement("div");
            summary.className = "result-summary";
            const allPassed = this.lastRun.scenarios.every((scenario) => scenario.passed);
            summary.textContent = `${this.lastRun.scenarios.length} scenario${this.lastRun.scenarios.length === 1 ? "" : "s"} · ${allPassed ? "All checks passed" : "Some checks need attention"}`;
            area.append(summary);
            for (const scenario of this.lastRun.scenarios) {
                const card = document.createElement("article");
                card.className = "scenario-result";
                const heading = document.createElement("div");
                heading.className = `scenario-heading ${scenario.passed ? "scenario-pass" : "scenario-fail"}`;
                const name = document.createElement("span");
                name.textContent = scenario.name;
                const status = document.createElement("span");
                status.textContent = scenario.passed ? "Passed" : "Failed";
                heading.append(name, status);
                card.append(heading);
                for (const cell of scenario.expectedCells) {
                    const detail = document.createElement("div");
                    detail.className = "scenario-detail";
                    detail.textContent = `${cell.cellName}: expected ${cell.expectedValue}, got ${cell.actualValue ?? cell.error ?? "no value"}`;
                    card.append(detail);
                }
                area.append(card);
            }
            if (this.lastRun.scenarios.length === 0) {
                const empty = document.createElement("div");
                empty.className = "result-placeholder";
                empty.textContent = "No test scenarios are defined in this worksheet.";
                area.append(empty);
            }
            return;
        }
        const summary = document.createElement("div");
        summary.className = "result-summary";
        summary.textContent = `${this.lastRun.results.length} formula result${this.lastRun.results.length === 1 ? "" : "s"} · ${this.lastRun.worksheetName}`;
        area.append(summary);
        if (this.lastRun.results.length === 0) {
            const empty = document.createElement("div");
            empty.className = "result-placeholder";
            empty.textContent = "No formula cells were evaluated.";
            area.append(empty);
            return;
        }
        const list = document.createElement("ul");
        list.className = "result-list";
        for (const result of this.lastRun.results) {
            const row = document.createElement("li");
            row.className = "result-row";
            const name = document.createElement("span");
            name.className = "result-cell-name";
            name.textContent = result.cellName;
            const value = document.createElement("span");
            value.className = "result-value";
            value.textContent = result.displayOutput;
            row.append(name, value);
            list.append(row);
        }
        area.append(list);
    }
    async onClick(event) {
        const target = event.target instanceof Element ? event.target.closest("[data-action]") : null;
        if (!target || target instanceof HTMLInputElement && target.disabled)
            return;
        const action = target.dataset.action;
        switch (action) {
            case "open":
                this.querySelector('[data-role="xml-file"]')?.click();
                break;
            case "save":
                await this.saveWorksheet();
                break;
            case "add-cell":
                this.addCell();
                break;
            case "delete-cell":
                this.deleteCell();
                break;
            case "select-cell":
                this.selectCell(Number(target.dataset.index));
                break;
            case "save-cell":
                this.saveCell();
                break;
            case "cancel-cell":
                this.cancelCell();
                break;
            case "run-all":
                await this.runWorksheet(null);
                break;
            case "run-through":
                if (this.selectedIndex !== null)
                    await this.runWorksheet(this.selectedIndex);
                break;
            case "toggle-overrides": {
                const editor = this.querySelector('[data-role="override-editor"]');
                this.overridesOpen = !this.overridesOpen;
                if (editor)
                    editor.dataset.open = String(this.overridesOpen);
                break;
            }
            case "load-inputs":
                this.querySelector('[data-role="input-file"]')?.click();
                break;
        }
    }
    onInput(event) {
        const target = event.target;
        if (!(target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement))
            return;
        if (target.dataset.draft && this.draft) {
            const field = target.dataset.draft;
            if (field === "name" || field === "formula" || field === "comments") {
                this.draft[field] = target.value;
                this.draftIsDirty = true;
            }
        }
        if (target.id === "worksheet-name")
            this.worksheet.name = target.value;
        if (target.dataset.role === "override-json")
            this.overrideJson = target.value;
    }
    async onChange(event) {
        const target = event.target;
        if (target instanceof HTMLSelectElement && target.dataset.role === "scenario") {
            this.selectedScenario = target.value;
            return;
        }
        if (!(target instanceof HTMLInputElement))
            return;
        if (target.dataset.role === "test-mode") {
            this.testMode = target.checked;
            const runThroughButton = this.querySelector('[data-action="run-through"]');
            if (runThroughButton)
                runThroughButton.disabled = this.isRunning || this.testMode || this.selectedIndex === null;
            return;
        }
        if (target.dataset.role === "xml-file" && target.files?.[0]) {
            await this.openWorksheetFile(target.files[0]);
            target.value = "";
        }
        else if (target.dataset.role === "input-file" && target.files?.[0]) {
            await this.openInputFile(target.files[0]);
            target.value = "";
        }
    }
    onKeyDown(event) {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "s") {
            event.preventDefault();
            void this.saveWorksheet();
        }
        if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
            event.preventDefault();
            void this.runWorksheet(null);
        }
        if (event.target instanceof HTMLElement && event.target.classList.contains("splitter")) {
            const width = Number.parseInt(getComputedStyle(this).getPropertyValue("--sidebar-width"), 10) || 290;
            if (event.key === "ArrowLeft" || event.key === "ArrowRight") {
                event.preventDefault();
                const next = Math.max(210, Math.min(460, width + (event.key === "ArrowRight" ? 16 : -16)));
                this.style.setProperty("--sidebar-width", `${next}px`);
                event.target.setAttribute("aria-valuenow", String(next));
            }
        }
    }
    addCell() {
        if (!this.confirmDiscardDraft())
            return;
        const nextId = Math.max(0, ...this.worksheet.cells.map((cell) => cell.id)) + 1;
        this.selectedIndex = null;
        this.draft = { id: nextId, name: `Cell${nextId}`, formula: "", comments: "" };
        this.draftIsDirty = false;
        this.mobileView = "editor";
        this.render();
        this.querySelector('[data-draft="name"]')?.focus();
    }
    selectCell(index) {
        if (!Number.isInteger(index) || index < 0 || index >= this.worksheet.cells.length || !this.confirmDiscardDraft())
            return;
        this.selectedIndex = index;
        this.draft = { ...this.worksheet.cells[index] };
        this.draftIsDirty = false;
        this.mobileView = "editor";
        this.render();
        this.querySelector('[data-draft="name"]')?.focus();
    }
    saveCell() {
        if (!this.draft)
            return false;
        const name = this.querySelector('[data-draft="name"]');
        const formula = this.querySelector('[data-draft="formula"]');
        const comments = this.querySelector('[data-draft="comments"]');
        if (!name || !formula || !comments)
            return false;
        const cellName = name.value.trim();
        if (!cellName) {
            name.focus();
            this.showStatus("A cell name is required.", "error");
            return false;
        }
        const duplicate = this.worksheet.cells.findIndex((cell, index) => index !== this.selectedIndex && cell.name.toLocaleLowerCase() === cellName.toLocaleLowerCase());
        if (duplicate >= 0) {
            name.focus();
            this.showStatus(`A cell named “${cellName}” already exists.`, "error");
            return false;
        }
        this.draft = { ...this.draft, name: cellName, formula: formula.value, comments: comments.value };
        if (this.selectedIndex === null) {
            this.worksheet.cells.push(this.draft);
            this.selectedIndex = this.worksheet.cells.length - 1;
        }
        else {
            this.worksheet.cells[this.selectedIndex] = this.draft;
        }
        this.draft = { ...this.draft };
        this.draftIsDirty = false;
        this.render();
        this.showStatus("Cell saved to this worksheet.");
        return true;
    }
    cancelCell() {
        this.draft = null;
        this.selectedIndex = null;
        this.draftIsDirty = false;
        this.mobileView = "list";
        this.render();
    }
    deleteCell() {
        if (this.selectedIndex === null || !this.confirmDiscardDraft())
            return;
        const [removed] = this.worksheet.cells.splice(this.selectedIndex, 1);
        this.selectedIndex = null;
        this.draft = null;
        this.draftIsDirty = false;
        this.mobileView = "list";
        this.render();
        this.showStatus(`Deleted ${removed.name || "worksheet cell"}.`);
    }
    confirmDiscardDraft() {
        if (!this.draftIsDirty)
            return true;
        return window.confirm("Discard unsaved changes to this cell?");
    }
    async openWorksheetFile(file) {
        if (!this.confirmDiscardDraft())
            return;
        try {
            const response = await fetch("/api/worksheets/open", {
                method: "POST",
                headers: { "Content-Type": "text/plain; charset=utf-8" },
                body: await file.text(),
            });
            const worksheet = await this.readResponse(response);
            this.worksheet = worksheet;
            this.selectedIndex = null;
            this.draft = null;
            this.draftIsDirty = false;
            this.lastRun = null;
            this.runError = null;
            this.selectedScenario = "";
            this.mobileView = "list";
            this.render();
            this.showStatus(`Opened ${file.name}.`);
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    async saveWorksheet() {
        if (this.draft && (this.draftIsDirty || this.selectedIndex === null) && !this.saveCell())
            return;
        const nameInput = this.querySelector("#worksheet-name");
        if (nameInput)
            this.worksheet.name = nameInput.value.trim() || "Untitled worksheet";
        try {
            const response = await fetch("/api/worksheets/save", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify(this.worksheet),
            });
            const xml = await this.readResponse(response);
            const blob = new Blob([xml], { type: "application/xml;charset=utf-8" });
            const url = URL.createObjectURL(blob);
            const link = document.createElement("a");
            link.href = url;
            link.download = `${this.safeFileName(this.worksheet.name)}.xml`;
            link.click();
            URL.revokeObjectURL(url);
            this.showStatus("Worksheet XML downloaded.");
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    async runWorksheet(throughCellIndex) {
        if (this.draft && (this.draftIsDirty || this.selectedIndex === null) && !this.saveCell())
            return;
        const testMode = this.testMode;
        const scenario = this.selectedScenario;
        let inputOverrides = {};
        if (!testMode) {
            try {
                const parsed = JSON.parse(this.overrideJson || "{}");
                if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
                    throw new Error("Input overrides must be a JSON object.");
                }
                inputOverrides = Object.fromEntries(Object.entries(parsed).map(([key, value]) => [key, String(value)]));
            }
            catch (error) {
                this.showStatus(this.errorMessage(error), "error");
                return;
            }
        }
        this.isRunning = true;
        this.runError = null;
        this.render();
        try {
            const request = {
                worksheet: this.worksheet,
                inputOverrides,
                testMode,
                scenario: scenario || null,
            };
            if (throughCellIndex !== null)
                request.throughCellIndex = throughCellIndex;
            const response = await fetch("/api/worksheets/run", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify(request),
            });
            this.lastRun = await this.readResponse(response);
            this.runError = null;
        }
        catch (error) {
            this.lastRun = null;
            this.runError = this.errorMessage(error);
        }
        finally {
            this.isRunning = false;
            this.render();
        }
    }
    async openInputFile(file) {
        try {
            const parsed = JSON.parse(await file.text());
            if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
                throw new Error("The inputs file must contain a JSON object.");
            }
            const values = Object.fromEntries(Object.entries(parsed).map(([key, value]) => [key, String(value)]));
            const editor = this.querySelector('[data-role="override-json"]');
            this.overrideJson = JSON.stringify(values, null, 2);
            if (editor)
                editor.value = this.overrideJson;
            this.showStatus(`Loaded input values from ${file.name}.`);
        }
        catch (error) {
            this.showStatus(this.errorMessage(error), "error");
        }
    }
    async readResponse(response) {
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
        if (response.headers.get("content-type")?.includes("application/xml")) {
            return await response.text();
        }
        return await response.json();
    }
    onSplitterPointerDown(event) {
        const target = event.target;
        if (!(target instanceof HTMLElement) || !target.classList.contains("splitter") || window.matchMedia("(max-width: 680px)").matches)
            return;
        event.preventDefault();
        const startX = event.clientX;
        const startWidth = Number.parseInt(getComputedStyle(this).getPropertyValue("--sidebar-width"), 10) || 290;
        const move = (moveEvent) => {
            const width = Math.max(210, Math.min(460, startWidth + moveEvent.clientX - startX));
            this.style.setProperty("--sidebar-width", `${width}px`);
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
        return safe || "worksheet";
    }
}
if (!customElements.get("worksheet-editor")) {
    customElements.define("worksheet-editor", WorksheetEditorElement);
}
