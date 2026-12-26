export class IntegrationXmlDocument {
    currentDocument = null;
    get document() {
        return this.currentDocument;
    }
    get root() {
        return this.currentDocument?.documentElement ?? null;
    }
    get stepsContainer() {
        return this.root
            ? Array.from(this.root.children).find((child) => child.localName === "Steps") ?? null
            : null;
    }
    get steps() {
        return this.stepsContainer ? Array.from(this.stepsContainer.children) : [];
    }
    createNew() {
        this.currentDocument = document.implementation.createDocument("", "Integration");
        this.currentDocument.documentElement.setAttribute("Name", "Untitled integration");
        const comments = this.currentDocument.createElement("Comments");
        comments.textContent = "";
        this.currentDocument.documentElement.appendChild(comments);
        this.currentDocument.documentElement.appendChild(this.currentDocument.createElement("Steps"));
        return this.currentDocument;
    }
    load(xml) {
        const parsed = new DOMParser().parseFromString(xml, "application/xml");
        const parserError = parsed.querySelector("parsererror");
        if (parserError)
            throw new Error(parserError.textContent || "The XML document is invalid.");
        if (parsed.documentElement.localName !== "Integration") {
            throw new Error("The XML document must have an Integration root element.");
        }
        this.currentDocument = parsed;
        this.ensureSteps();
        return parsed;
    }
    ensureSteps() {
        const existing = this.stepsContainer;
        if (existing || !this.root || !this.currentDocument)
            return existing;
        const steps = this.currentDocument.createElementNS(this.root.namespaceURI, "Steps");
        this.root.appendChild(steps);
        return steps;
    }
    serialize() {
        if (!this.currentDocument)
            return "";
        return `<?xml version="1.0" encoding="utf-8"?>\n${new XMLSerializer().serializeToString(this.currentDocument)}`;
    }
    rootComments() {
        const comments = this.root
            ? Array.from(this.root.children).find((child) => child.localName === "Comments")
            : null;
        return comments?.textContent ?? "";
    }
    setRootComments(value) {
        if (!this.root || !this.currentDocument)
            return;
        let comments = Array.from(this.root.children).find((child) => child.localName === "Comments");
        if (!comments && value) {
            comments = this.currentDocument.createElement("Comments");
            this.root.insertBefore(comments, this.root.firstElementChild);
        }
        if (comments) {
            if (value)
                comments.textContent = value;
            else
                comments.parentNode?.removeChild(comments);
        }
    }
    setSimpleChild(parent, name, value) {
        let child = Array.from(parent.children).find((element) => element.localName === name);
        if (!child && value && this.currentDocument) {
            child = this.currentDocument.createElementNS(parent.namespaceURI, name);
            parent.appendChild(child);
        }
        if (child)
            child.textContent = value;
    }
    stepComment(step) {
        return this.getAssociatedComment(step)?.data.trim() ?? "";
    }
    setStepComment(step, value) {
        if (!this.currentDocument)
            return;
        const clean = value.replaceAll("--", "—").replace(/-+$/g, "-");
        let comment = this.getAssociatedComment(step);
        if (!clean.trim()) {
            comment?.parentNode?.removeChild(comment);
            return;
        }
        if (!comment) {
            comment = this.currentDocument.createComment(clean);
            step.parentNode?.insertBefore(comment, step);
        }
        else {
            comment.data = clean;
        }
    }
    innerXml(element) {
        const serializer = new XMLSerializer();
        return Array.from(element.childNodes).map((child) => serializer.serializeToString(child)).join("");
    }
    rootAdvancedXml() {
        if (!this.root)
            return "";
        return Array.from(this.root.children)
            .filter((child) => !["Comments", "Steps"].includes(child.localName))
            .map((child) => new XMLSerializer().serializeToString(child))
            .join("\n");
    }
    applyStepXml(step, xml) {
        if (!this.currentDocument)
            return;
        const fragment = this.parseFragment(xml);
        const children = Array.from(fragment.childNodes).map((node) => this.currentDocument.importNode(node, true));
        step.replaceChildren(...children);
    }
    applyRootXml(xml) {
        if (!this.currentDocument || !this.root)
            return;
        const fragment = this.parseFragment(xml);
        const currentElements = Array.from(this.root.children)
            .filter((child) => !["Comments", "Steps"].includes(child.localName));
        for (const child of currentElements)
            child.parentNode?.removeChild(child);
        for (const child of Array.from(fragment.children)) {
            const imported = this.currentDocument.importNode(child, true);
            this.insertRootChild(imported);
        }
    }
    insertRootChild(element) {
        this.root?.insertBefore(element, this.stepsContainer);
    }
    parseFragment(xml) {
        const namespaceAttributes = this.root
            ? Array.from(this.root.attributes)
                .filter((attribute) => attribute.name === "xmlns" || attribute.name.startsWith("xmlns:"))
                .map((attribute) => `${attribute.name}="${this.escapeAttribute(attribute.value)}"`).join(" ")
            : "";
        const wrapped = new DOMParser().parseFromString(`<editor-fragment ${namespaceAttributes}>${xml}</editor-fragment>`, "application/xml");
        const parserError = wrapped.querySelector("parsererror");
        if (parserError)
            throw new Error(parserError.textContent || "The XML fragment is invalid.");
        return wrapped.documentElement;
    }
    getAssociatedComment(step) {
        let sibling = step.previousSibling;
        while (sibling && sibling.nodeType === Node.TEXT_NODE && !sibling.textContent?.trim())
            sibling = sibling.previousSibling;
        return sibling?.nodeType === Node.COMMENT_NODE ? sibling : null;
    }
    escapeAttribute(value) {
        return value
            .replaceAll("&", "&amp;")
            .replaceAll("<", "&lt;")
            .replaceAll(">", "&gt;")
            .replaceAll("\"", "&quot;")
            .replaceAll("'", "&#39;");
    }
}
