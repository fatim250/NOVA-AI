import JSZip from "jszip";

const BLOCKED_EXTENSIONS = new Set([
  ".exe",
  ".bat",
  ".cmd",
  ".ps1",
  ".psm1",
  ".vbs",
  ".vbe",
  ".js",
  ".jse",
  ".wsf",
  ".wsh",
  ".msi",
  ".msp",
  ".com",
  ".scr",
  ".pif",
  ".hta",
  ".cpl",
  ".reg",
  ".dll",
  ".sys",
  ".lnk",
]);

const BLOCKED_PATH_PATTERNS = [
  /\\windows(\\|$)/i,
  /\/windows(\/|$)/i,
  /system32/i,
  /syswow64/i,
  /program files/i,
  /programdata/i,
];

function escapeXml(raw: string): string {
  return raw
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&apos;");
}

export interface SafeDocumentResult {
  ok: boolean;
  fileName: string;
  virtualPath: string;
  sizeLabel: string;
  message: string;
}

export async function createAndDownloadSafeDocument(opts: {
  title: string;
  folder?: string;
  format?: string;
  content: string;
  overwrite?: boolean;
  existingNames?: string[];
}): Promise<SafeDocumentResult> {
  const folderRaw = (opts.folder || "Documents").trim();
  for (const rx of BLOCKED_PATH_PATTERNS) {
    if (rx.test(folderRaw) || rx.test(opts.title)) {
      return {
        ok: false,
        fileName: "",
        virtualPath: "",
        sizeLabel: "0 KB",
        message: "Blocked for safety: Notch never writes inside Windows or Program Files.",
      };
    }
  }

  const rawFormat = (opts.format || "").trim().toLowerCase().replace(/^\./, "");
  let cleanName = (opts.title || "Untitled_Document")
    .trim()
    .replace(/[<>:"/\\|?*]+/g, "_")
    .slice(0, 90);
  if (!cleanName) cleanName = "Untitled_Document";

  const existingExtMatch = cleanName.match(/(\.[a-z0-9]{1,8})$/i);
  const ext = existingExtMatch
    ? existingExtMatch[1].toLowerCase()
    : `.${rawFormat || "docx"}`;

  if (BLOCKED_EXTENSIONS.has(ext)) {
    return {
      ok: false,
      fileName: cleanName,
      virtualPath: "",
      sizeLabel: "0 KB",
      message: `Blocked for safety: creating executable or script files (${ext}) is not allowed.`,
    };
  }

  if (!existingExtMatch) {
    cleanName = `${cleanName}${ext}`;
  }

  // Non-overwrite numbering: save as "Name (2).ext" unless overwrite was explicitly asked
  const existingSet = new Set((opts.existingNames ?? []).map((n) => n.toLowerCase()));
  if (!opts.overwrite && existingSet.has(cleanName.toLowerCase())) {
    const stem = cleanName.slice(0, cleanName.length - ext.length);
    let idx = 2;
    while (existingSet.has(`${stem} (${idx})${ext}`.toLowerCase())) {
      idx++;
    }
    cleanName = `${stem} (${idx})${ext}`;
  }

  let blob: Blob;
  if (ext === ".docx") {
    const zip = new JSZip();
    const paragraphs = (opts.content || "")
      .split(/\r?\n/)
      .map((line) => `<w:p><w:r><w:t xml:space="preserve">${escapeXml(line)}</w:t></w:r></w:p>`)
      .join("");

    zip.file(
      "[Content_Types].xml",
      `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
</Types>`
    );
    zip.file(
      "_rels/.rels",
      `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
</Relationships>`
    );
    zip.file(
      "word/document.xml",
      `<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
  <w:body>${paragraphs}<w:sectPr/></w:body>
</w:document>`
    );
    blob = await zip.generateAsync({
      type: "blob",
      mimeType:
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    });
  } else {
    blob = new Blob([opts.content || ""], { type: "text/plain;charset=utf-8" });
  }

  // Trigger safe browser download
  if (typeof window !== "undefined" && typeof document !== "undefined") {
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = cleanName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 4000);
  }

  const kb = Math.max(1, Math.round(blob.size / 1024));
  const cleanFolder = folderRaw.replace(/^\/+|\/+$/g, "") || "Documents";
  const virtualPath = /^[a-zA-Z]:\\/.test(cleanFolder)
    ? `${cleanFolder}\\${cleanName}`
    : `C:\\Users\\Demo\\${cleanFolder}\\${cleanName}`;

  return {
    ok: true,
    fileName: cleanName,
    virtualPath,
    sizeLabel: `${kb} KB`,
    message: `Saved ${cleanName} to ${cleanFolder}.`,
  };
}
