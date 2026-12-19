import test from "node:test";
import assert from "node:assert/strict";
import type { AddressInfo } from "node:net";

process.env.NOVA_DISABLE_AUTOSTART = "1";

test("Backend API routes: architecture, updates, providers, activity, memory search redaction & /api/dev/analyze security", async () => {
  const { createNovaApp } = await import("../server");
  const { httpServer } = await createNovaApp({ enableVite: false });

  await new Promise<void>((resolve) => {
    httpServer.listen(0, "127.0.0.1", () => resolve());
  });

  try {
    const addr = httpServer.address() as AddressInfo;
    const baseUrl = `http://127.0.0.1:${addr.port}`;

    // 1. /api/core/architecture
    const archRes = await fetch(`${baseUrl}/api/core/architecture`);
    assert.equal(archRes.status, 200);
    const archJson = (await archRes.json()) as { ok: boolean; version: string; diagnostics: { adaptation: { mode: string } } };
    assert.equal(archJson.ok, true);
    assert.equal(archJson.version, "4.6.0");
    assert.ok(archJson.diagnostics.adaptation.mode);

    // 2. /api/notch/updates & /api/agent/capabilities & /api/providers/status
    const updRes = await fetch(`${baseUrl}/api/notch/updates`);
    assert.equal(updRes.status, 200);
    const updJson = (await updRes.json()) as { currentVersion: string; latestVersion: string; product: string; executable: string };
    assert.equal(updJson.currentVersion, "4.6.0");
    assert.equal(updJson.latestVersion, "4.6.0");
    assert.equal(updJson.product, "NOVA");
    assert.equal(updJson.executable, "NOVA.exe");

    const capRes = await fetch(`${baseUrl}/api/agent/capabilities`);
    assert.equal(capRes.status, 200);
    const capJson = (await capRes.json()) as { version: string; nativeWindowsExecution: boolean; liveModel: string };
    assert.equal(capJson.version, "4.6.0");
    assert.equal(capJson.nativeWindowsExecution, false);
    assert.equal(capJson.liveModel, "gemini-4-live");

    const provRes = await fetch(`${baseUrl}/api/providers/status`);
    assert.equal(provRes.status, 200);
    const provJson = (await provRes.json()) as { version: string; providers: Array<{ id: string }> };
    assert.equal(provJson.version, "4.6.0");
    assert.ok(provJson.providers.some((p) => p.id === "gemini"));

    // 2b. /api/unified/modules & /api/unified/migration-status
    const modListRes = await fetch(`${baseUrl}/api/unified/modules`);
    assert.equal(modListRes.status, 200);
    const modListJson = (await modListRes.json()) as { ok: boolean; product: string; totalCount: number };
    assert.equal(modListJson.ok, true);
    assert.equal(modListJson.product, "NOVA");
    assert.ok(modListJson.totalCount >= 12);

    const disableCoreRes = await fetch(`${baseUrl}/api/unified/modules`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ moduleId: "permissions_vault", enabled: false }),
    });
    assert.equal(disableCoreRes.status, 409);

    const enablePhoneRes = await fetch(`${baseUrl}/api/unified/modules`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ moduleId: "phone_link", enabled: true }),
    });
    assert.equal(enablePhoneRes.status, 200);

    const migRes = await fetch(`${baseUrl}/api/unified/migration-status`);
    assert.equal(migRes.status, 200);
    const migJson = (await migRes.json()) as { ok: boolean; canonicalExecutable: string; backupAndRollbackSupported: boolean };
    assert.equal(migJson.ok, true);
    assert.equal(migJson.canonicalExecutable, "NOVA.exe");
    assert.equal(migJson.backupAndRollbackSupported, true);

    // 3. /api/memory/search redacts secrets and ranks weighted hits
    const memRes = await fetch(`${baseUrl}/api/memory/search`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        query: "companion",
        entries: [
          {
            category: "projects",
            title: "NOVA Companion Registry",
            content: "PIN lockout and AIzaSyAbCdEfGhIjKlMnOpQrStUvWxYz123456 redacted cleanly.",
          },
          {
            category: "preferences",
            title: "Theme",
            content: "Obsidian frosted dark layout.",
          },
        ],
      }),
    });
    assert.equal(memRes.status, 200);
    const memJson = (await memRes.json()) as { ok: boolean; count: number; hits: Array<{ entry: { title: string; content: string } }> };
    assert.equal(memJson.ok, true);
    assert.equal(memJson.count, 1);
    assert.equal(memJson.hits[0].entry.title, "NOVA Companion Registry");
    assert.equal(memJson.hits[0].entry.content.includes("AIzaSy"), false, "Memory search response must redact secrets");

    // 4. /api/dev/analyze blocks Private mode (403) and blocks path traversal (403)
    const privRes = await fetch(`${baseUrl}/api/dev/analyze`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ privacyMode: "PRIVATE" }),
    });
    assert.equal(privRes.status, 403);

    const travRes = await fetch(`${baseUrl}/api/dev/analyze`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ privacyMode: "CONTEXT", subpath: "../../etc" }),
    });
    assert.equal(travRes.status, 403);

    const devRes = await fetch(`${baseUrl}/api/dev/analyze`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ privacyMode: "CONTEXT", subpath: "Nova.Core", includeAiBrief: false }),
    });
    assert.equal(devRes.status, 200);
    const devJson = (await devRes.json()) as { ok: boolean; totalFilesScanned: number; detectedStacks: string[] };
    assert.equal(devJson.ok, true);
    assert.ok(devJson.totalFilesScanned >= 8, "Should scan Nova.Core C# files");
    assert.ok(devJson.detectedStacks.some((s) => s.includes("C#") || s.includes(".NET")));

    // 5. /api/core/activity reflects event bus activity recorded from the scan above
    const actRes = await fetch(`${baseUrl}/api/core/activity?limit=10`);
    assert.equal(actRes.status, 200);
    const actJson = (await actRes.json()) as { ok: boolean; count: number; events: Array<{ topic: string }> };
    assert.equal(actJson.ok, true);
    assert.ok(actJson.count >= 1);
  } finally {
    await new Promise<void>((resolve) => httpServer.close(() => resolve()));
  }
});
