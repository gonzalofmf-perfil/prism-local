import * as pdfjs from "./pdfjs/build/pdf.mjs";

globalThis.pdfjsLib = pdfjs;
pdfjs.GlobalWorkerOptions.workerSrc = "./pdfjs/build/pdf.worker.min.mjs";
const { EventBus, PDFLinkService, PDFViewer } = await import("./pdfjs/web/pdf_viewer.mjs");

const ui = Object.fromEntries([...document.querySelectorAll("[id]")].map(node => [node.id, node]));
const revision = new URLSearchParams(location.search).get("revision");
const eventBus = new EventBus();
const linkService = new PDFLinkService({ eventBus });
linkService.externalLinkEnabled = false;
const viewer = new PDFViewer({
  container: ui.container, viewer: ui.viewer, eventBus, linkService,
  annotationMode: pdfjs.AnnotationMode.ENABLE, imageResourcesPath: "pdfjs/web/images/",
});
linkService.setViewer(viewer);

new ResizeObserver(() => {
  document.documentElement.style.setProperty("--toolbar-height", `${ui.controls.offsetHeight}px`);
}).observe(ui.controls);

function updatePage() {
  ui.page.value = viewer.currentPageNumber;
  ui.previous.disabled = viewer.currentPageNumber <= 1;
  ui.next.disabled = viewer.currentPageNumber >= viewer.pagesCount;
}

eventBus.on("pagesinit", () => {
  viewer.currentScaleValue = "page-width";
  ui.page.max = viewer.pagesCount;
  ui.total.textContent = `de ${viewer.pagesCount}`;
  updatePage();
});
eventBus.on("pagechanging", updatePage);
ui.previous.onclick = () => viewer.previousPage();
ui.next.onclick = () => viewer.nextPage();
ui.page.onchange = () => {
  viewer.currentPageNumber = Math.max(1, Math.min(viewer.pagesCount, Number(ui.page.value) || 1));
  updatePage();
};
ui.zoomOut.onclick = () => viewer.decreaseScale();
ui.zoomIn.onclick = () => viewer.increaseScale();
ui.fit.onclick = () => { viewer.currentScaleValue = "page-width"; };

function jumpToSource(event) {
  if (event.button !== 0 || event.target.closest("a, input, button, .annotationLayer section")) return;
  const selection = getSelection();
  const selected = selection?.toString().trim();
  const caret = document.caretPositionFromPoint?.(event.clientX, event.clientY);
  const caretElement = caret?.offsetNode.nodeType === Node.TEXT_NODE
    ? caret.offsetNode.parentElement
    : caret?.offsetNode;
  const clicked = event.target.closest(".textLayer span") || caretElement?.closest?.(".textLayer span");
  const text = (selected || clicked?.textContent.trim() || "").slice(0, 160);
  const anchor = selected ? selection.getRangeAt(0).startContainer.parentElement : event.target;
  const page = anchor?.closest(".page[data-page-number]");
  const number = Number(page?.dataset.pageNumber);
  if (!number) return;
  const canvas = page.querySelector(".canvasWrapper");
  const view = viewer.getPageView(number - 1);
  if (!canvas || !view?.pdfPage) return;
  const bounds = canvas.getBoundingClientRect();
  const firstTextRect = selected ? selection.getRangeAt(0).getClientRects()[0] : null;
  const clientX = firstTextRect ? (firstTextRect.left + firstTextRect.right) / 2 : event.clientX;
  const clientY = firstTextRect ? (firstTextRect.top + firstTextRect.bottom) / 2 : event.clientY;
  const [x, y] = view.getPagePoint(
    (clientX - bounds.left) * view.viewport.width / bounds.width,
    (clientY - bounds.top) * view.viewport.height / bounds.height);
  chrome.webview.postMessage({
    type: "source-location", revision, page: number,
    x: x - view.pdfPage.view[0], y: view.pdfPage.view[3] - y, text: text || "",
  });
}

for (const gesture of ["pointerup", "dblclick"]) {
  ui.viewer.addEventListener(gesture, event => requestAnimationFrame(() => jumpToSource(event)));
}

try {
  const result = await pdfjs.getDocument({
    url: `https://prism-document.local/document.pdf?revision=${encodeURIComponent(revision)}`,
    cMapUrl: "pdfjs/cmaps/", cMapPacked: true,
    standardFontDataUrl: "pdfjs/standard_fonts/", wasmUrl: "pdfjs/wasm/",
    disableRange: true, isEvalSupported: false,
  }).promise;
  viewer.setDocument(result);
  linkService.setDocument(result);
} catch (error) {
  ui.error.textContent = "No se pudo abrir la vista previa del PDF.";
  ui.error.hidden = false;
  chrome.webview.postMessage({ type: "preview-error", revision, detail: String(error) });
}
