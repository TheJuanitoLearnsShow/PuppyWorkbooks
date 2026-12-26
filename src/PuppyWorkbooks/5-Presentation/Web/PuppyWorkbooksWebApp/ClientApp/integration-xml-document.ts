export class IntegrationXmlDocument {
  private currentDocument: XMLDocument | null = null;

  get document(): XMLDocument | null {
    return this.currentDocument;
  }

  get root(): Element | null {
    return this.currentDocument?.documentElement ?? null;
  }

  get stepsContainer(): Element | null {
    return this.root
      ? Array.from(this.root.children).find((child) => child.localName === "Steps") ?? null
      : null;
  }

  get steps(): Element[] {
    return this.stepsContainer ? Array.from(this.stepsContainer.children) : [];
  }

  createNew(): XMLDocument {
    this.currentDocument = document.implementation.createDocument("", "Integration");
    this.currentDocument.documentElement.setAttribute("Name", "Untitled integration");
    const comments = this.currentDocument.createElement("Comments");
    comments.textContent = "";
    this.currentDocument.documentElement.appendChild(comments);
    this.currentDocument.documentElement.appendChild(this.currentDocument.createElement("Steps"));
    return this.currentDocument;
  }

  load(xml: string): XMLDocument {
    const parsed = new DOMParser().parseFromString(xml, "application/xml");
    const parserError = parsed.querySelector("parsererror");
    if (parserError) throw new Error(parserError.textContent || "The XML document is invalid.");
    if (parsed.documentElement.localName !== "Integration") {
      throw new Error("The XML document must have an Integration root element.");
    }
    this.currentDocument = parsed;
    this.ensureSteps();
    return parsed;
  }

  ensureSteps(): Element | null {
    const existing = this.stepsContainer;
    if (existing || !this.root || !this.currentDocument) return existing;
    const steps = this.currentDocument.createElementNS(this.root.namespaceURI, "Steps");
    this.root.appendChild(steps);
    return steps;
  }

  serialize(): string {
    if (!this.currentDocument) return "";
    return `<?xml version="1.0" encoding="utf-8"?>\n${new XMLSerializer().serializeToString(this.currentDocument)}`;
  }

  rootComments(): string {
    const comments = this.root
      ? Array.from(this.root.children).find((child) => child.localName === "Comments")
      : null;
    return comments?.textContent ?? "";
  }

  setRootComments(value: string): void {
    if (!this.root || !this.currentDocument) return;
    let comments = Array.from(this.root.children).find((child) => child.localName === "Comments");
    if (!comments && value) {
      comments = this.currentDocument.createElement("Comments");
      this.root.insertBefore(comments, this.root.firstElementChild);
    }
    if (comments) {
      if (value) comments.textContent = value;
      else comments.parentNode?.removeChild(comments);
    }
  }

  setSimpleChild(parent: Element, name: string, value: string): void {
    let child = Array.from(parent.children).find((element) => element.localName === name);
    if (!child && value && this.currentDocument) {
      child = this.currentDocument.createElementNS(parent.namespaceURI, name);
      parent.appendChild(child);
    }
    if (child) child.textContent = value;
  }

  stepComment(step: Element): string {
    return this.getAssociatedComment(step)?.data.trim() ?? "";
  }

  setStepComment(step: Element, value: string): void {
    if (!this.currentDocument) return;
    const clean = value.replaceAll("--", "—").replace(/-+$/g, "-");
    let comment = this.getAssociatedComment(step);
    if (!clean.trim()) {
      comment?.parentNode?.removeChild(comment);
      return;
    }
    if (!comment) {
      comment = this.currentDocument.createComment(clean);
      step.parentNode?.insertBefore(comment, step);
    } else {
      comment.data = clean;
    }
  }

  innerXml(element: Element): string {
    const serializer = new XMLSerializer();
    return Array.from(element.childNodes).map((child) => serializer.serializeToString(child)).join("");
  }

  rootAdvancedXml(): string {
    if (!this.root) return "";
    return Array.from(this.root.children)
      .filter((child) => !["Comments", "Steps"].includes(child.localName))
      .map((child) => new XMLSerializer().serializeToString(child))
      .join("\n");
  }

  applyStepXml(step: Element, xml: string): void {
    if (!this.currentDocument) return;
    const fragment = this.parseFragment(xml);
    const children = Array.from(fragment.childNodes).map((node) => this.currentDocument!.importNode(node, true));
    step.replaceChildren(...children);
  }

  applyRootXml(xml: string): void {
    if (!this.currentDocument || !this.root) return;
    const fragment = this.parseFragment(xml);
    const currentElements = Array.from(this.root.children)
      .filter((child) => !["Comments", "Steps"].includes(child.localName));
    for (const child of currentElements) child.parentNode?.removeChild(child);
    for (const child of Array.from(fragment.children)) {
      const imported = this.currentDocument.importNode(child, true);
      this.insertRootChild(imported as Element);
    }
  }

  insertRootChild(element: Element): void {
    this.root?.insertBefore(element, this.stepsContainer);
  }

  private parseFragment(xml: string): Element {
    const namespaceAttributes = this.root
      ? Array.from(this.root.attributes)
        .filter((attribute) => attribute.name === "xmlns" || attribute.name.startsWith("xmlns:"))
        .map((attribute) => `${attribute.name}="${this.escapeAttribute(attribute.value)}"`).join(" ")
      : "";
    const wrapped = new DOMParser().parseFromString(`<editor-fragment ${namespaceAttributes}>${xml}</editor-fragment>`, "application/xml");
    const parserError = wrapped.querySelector("parsererror");
    if (parserError) throw new Error(parserError.textContent || "The XML fragment is invalid.");
    return wrapped.documentElement;
  }

  getAssociatedComment(step: Element): Comment | null {
    let sibling = step.previousSibling;
    while (sibling && sibling.nodeType === Node.TEXT_NODE && !sibling.textContent?.trim()) sibling = sibling.previousSibling;
    return sibling?.nodeType === Node.COMMENT_NODE ? sibling as Comment : null;
  }

  private escapeAttribute(value: string): string {
    return value
      .replaceAll("&", "&amp;")
      .replaceAll("<", "&lt;")
      .replaceAll(">", "&gt;")
      .replaceAll("\"", "&quot;")
      .replaceAll("'", "&#39;");
  }
}
