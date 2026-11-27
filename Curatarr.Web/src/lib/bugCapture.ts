const MAX_WIDTH = 1280;
const MAX_DECODED_BYTES = 1_000_000;
const JPEG_PREFIX = "data:image/jpeg;base64,";

export async function captureBugScreenshot(): Promise<string | null> {
  try {
    const element = document.getElementById("app-content");
    if (!element) return null;

    const { default: html2canvas } = await import("html2canvas");
    const scale = Math.min(window.devicePixelRatio || 1, 1.5);
    const canvas = await html2canvas(element, {
      useCORS: true,
      backgroundColor: null,
      scale,
      width: element.scrollWidth,
      height: element.scrollHeight,
      windowWidth: document.documentElement.clientWidth,
      windowHeight: document.documentElement.clientHeight,
    });

    const output = document.createElement("canvas");
    const ratio = Math.min(1, MAX_WIDTH / canvas.width);
    output.width = Math.max(1, Math.round(canvas.width * ratio));
    output.height = Math.max(1, Math.round(canvas.height * ratio));

    const context = output.getContext("2d");
    if (!context) return null;
    context.drawImage(canvas, 0, 0, output.width, output.height);

    const dataUrl = output.toDataURL("image/jpeg", 0.7);
    if (!dataUrl.startsWith(JPEG_PREFIX)) return null;
    if (decodedLength(dataUrl) > MAX_DECODED_BYTES) return null;
    return dataUrl;
  } catch {
    return null;
  }
}

function decodedLength(dataUrl: string): number {
  const base64 = dataUrl.slice(JPEG_PREFIX.length);
  const padding = base64.endsWith("==") ? 2 : base64.endsWith("=") ? 1 : 0;
  return Math.floor((base64.length * 3) / 4) - padding;
}
