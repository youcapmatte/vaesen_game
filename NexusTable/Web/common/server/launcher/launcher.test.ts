import { S3Client } from "@aws-sdk/client-s3";
import { s3Signer } from "./bucket";
import {
  createDownloadLink,
  detectOs,
  downloadFileName,
  LINK_LIFETIME_SECONDS,
  listDownloads,
  orderRuntimes,
  parseRelease,
  type LauncherRelease,
  type SignGet,
} from "./launcher";

const SHA = "a".repeat(64);

const manifest = (files: unknown[], version: unknown = "0.1.0") => JSON.stringify({ version, published: "2026-12-05T12:00:00Z", files });

const release: LauncherRelease = {
  version: "0.1.0",
  files: [
    { runtime: "win-x64", key: "launcher/0.1.0/win-x64/NorseGamesLauncher.exe", size: 49_000_000, sha256: SHA },
    { runtime: "osx-arm64", key: "launcher/0.1.0/osx-arm64/NorseGamesLauncher", size: 47_000_000 },
    { runtime: "osx-x64", key: "launcher/0.1.0/osx-x64/NorseGamesLauncher", size: 47_500_000 },
    { runtime: "linux-x64", key: "launcher/0.1.0/linux-x64/NorseGamesLauncher", size: 48_000_000 },
  ],
};

const AGENTS = {
  windows: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
  mac: "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15",
  linux: "Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0",
  android: "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36",
  iphone: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1",
};

describe("parseRelease", () => {
  it("reads the version and the files", () => {
    const parsed = parseRelease(manifest([{ runtime: "win-x64", key: "launcher/0.1.0/win-x64/NorseGamesLauncher.exe", size: 12, sha256: SHA.toUpperCase() }]), "launcher");
    expect(parsed).toEqual({
      version: "0.1.0",
      published: "2026-12-05T12:00:00Z",
      files: [{ runtime: "win-x64", key: "launcher/0.1.0/win-x64/NorseGamesLauncher.exe", size: 12, sha256: SHA }],
    });
  });

  it("reads a file PowerShell wrote with a byte order mark", () => {
    expect(parseRelease(`﻿${manifest([])}`, "launcher").version).toBe("0.1.0");
  });

  it.each([
    ["a game build object", "objects/ab/abcdef"],
    ["another version's file", "launcher/0.0.9/win-x64/NorseGamesLauncher.exe"],
    ["another runtime's folder", "launcher/0.1.0/linux-x64/NorseGamesLauncher"],
    ["a path that climbs out", "launcher/0.1.0/win-x64/../../../live/Win64/manifest.json"],
    ["a nested path", "launcher/0.1.0/win-x64/extra/NorseGamesLauncher.exe"],
    ["the folder itself", "launcher/0.1.0/win-x64/"],
  ])("drops a file whose key is %s", (_what, key) => {
    expect(parseRelease(manifest([{ runtime: "win-x64", key, size: 1 }]), "launcher").files).toEqual([]);
  });

  it("drops unknown runtimes and keeps the first file of a runtime", () => {
    const parsed = parseRelease(manifest([
      { runtime: "win-arm64", key: "launcher/0.1.0/win-arm64/NorseGamesLauncher.exe", size: 1 },
      { runtime: "linux-x64", key: "launcher/0.1.0/linux-x64/NorseGamesLauncher", size: 1 },
      { runtime: "linux-x64", key: "launcher/0.1.0/linux-x64/Other", size: 2 },
      null,
    ]), "/launcher/");
    expect(parsed.files.map((f) => f.key)).toEqual(["launcher/0.1.0/linux-x64/NorseGamesLauncher"]);
  });

  it.each([[null], [""], ["../live"], ["0.1.0/win-x64"], ["1..2"], [7]])("refuses the version %p", (version) => {
    expect(() => parseRelease(manifest([], version), "launcher")).toThrow("version");
  });

  it("refuses what isn't JSON", () => {
    expect(() => parseRelease("<html>", "launcher")).toThrow("JSON");
  });
});

describe("the visitor's platform", () => {
  it.each([
    ["windows", AGENTS.windows, "windows"],
    ["mac", AGENTS.mac, "macos"],
    ["linux", AGENTS.linux, "linux"],
    ["android", AGENTS.android, undefined],
    ["iphone", AGENTS.iphone, undefined],
    ["nothing", "", undefined],
  ])("reads %s from the User-Agent", (_name, userAgent, os) => {
    expect(detectOs({ userAgent })).toBe(os);
  });

  it("trusts the platform hint when there is one", () => {
    expect(detectOs({ userAgent: "", platform: '"macOS"' })).toBe("macos");
  });

  it("puts the visitor's platform first and keeps the rest in order", () => {
    expect(orderRuntimes({ userAgent: AGENTS.windows }).runtimes).toEqual(["win-x64", "osx-arm64", "osx-x64", "linux-x64"]);
    expect(orderRuntimes({ userAgent: AGENTS.linux }).runtimes).toEqual(["linux-x64", "win-x64", "osx-arm64", "osx-x64"]);
    expect(orderRuntimes({ userAgent: AGENTS.android }).runtimes).toEqual(["win-x64", "osx-arm64", "osx-x64", "linux-x64"]);
  });

  it("offers a Mac Apple silicon first, unless the browser says it is an Intel one", () => {
    expect(orderRuntimes({ userAgent: AGENTS.mac }).runtimes.slice(0, 2)).toEqual(["osx-arm64", "osx-x64"]);
    expect(orderRuntimes({ userAgent: AGENTS.mac, architecture: '"arm"' }).runtimes.slice(0, 2)).toEqual(["osx-arm64", "osx-x64"]);
    expect(orderRuntimes({ userAgent: AGENTS.mac, architecture: '"x86"' }).runtimes.slice(0, 2)).toEqual(["osx-x64", "osx-arm64"]);
  });

  it("lists only the runtimes the release has", () => {
    const partial = { ...release, files: release.files.filter((f) => f.runtime !== "osx-x64") };
    const { downloads, os } = listDownloads(partial, { userAgent: AGENTS.mac });
    expect(os).toBe("macos");
    expect(downloads.map((d) => d.runtime)).toEqual(["osx-arm64", "win-x64", "linux-x64"]);
    expect(downloads[1]).toMatchObject({ label: "Windows", fileName: "NorseLauncher-0.1.0-win-x64.exe", size: 49_000_000, sha256: SHA });
  });
});

describe("createDownloadLink", () => {
  it("asks for a short-lived link to the runtime's own file, saved under a name with the version", async () => {
    const sign = jest.fn<ReturnType<SignGet>, Parameters<SignGet>>().mockResolvedValue("https://signed.example/x");
    await expect(createDownloadLink(release, "win-x64", sign)).resolves.toBe("https://signed.example/x");
    expect(sign).toHaveBeenCalledWith({
      key: "launcher/0.1.0/win-x64/NorseGamesLauncher.exe",
      expiresIn: LINK_LIFETIME_SECONDS,
      contentDisposition: 'attachment; filename="NorseLauncher-0.1.0-win-x64.exe"',
    });
  });

  it.each([["win-arm64"], [""], ["../win-x64"], ["launcher/0.1.0/win-x64/NorseGamesLauncher.exe"], ["__proto__"]])(
    "signs nothing for the runtime %p",
    async (runtime) => {
      const sign = jest.fn();
      await expect(createDownloadLink(release, runtime, sign)).resolves.toBeUndefined();
      expect(sign).not.toHaveBeenCalled();
    },
  );

  it("signs nothing for a runtime the release has no file for", async () => {
    const sign = jest.fn();
    await expect(createDownloadLink({ ...release, files: [] }, "linux-x64", sign)).resolves.toBeUndefined();
    expect(sign).not.toHaveBeenCalled();
  });

  it("names macOS and Linux files without an extension", () => {
    expect(downloadFileName("0.1.0", "osx-arm64")).toBe("NorseLauncher-0.1.0-osx-arm64");
    expect(downloadFileName("0.1.0", "linux-x64")).toBe("NorseLauncher-0.1.0-linux-x64");
  });
});

describe("the S3 link", () => {
  // Signing is local arithmetic on the credentials: nothing is sent to AWS.
  const client = new S3Client({
    region: "eu-central-1",
    credentials: { accessKeyId: "AKIAEXAMPLEEXAMPLE00", secretAccessKey: "not-a-real-secret" },
  });

  it("is a signed GET for that one object which expires after five minutes", async () => {
    const link = await createDownloadLink(release, "osx-arm64", s3Signer(client, "vaesen-game-builds"));
    const url = new URL(link!);

    expect(url.origin).toBe("https://vaesen-game-builds.s3.eu-central-1.amazonaws.com");
    expect(url.pathname).toBe("/launcher/0.1.0/osx-arm64/NorseGamesLauncher");
    expect(url.searchParams.get("X-Amz-Expires")).toBe("300");
    expect(url.searchParams.get("X-Amz-Algorithm")).toBe("AWS4-HMAC-SHA256");
    expect(url.searchParams.get("X-Amz-Credential")).toMatch(/^AKIAEXAMPLEEXAMPLE00\/\d{8}\/eu-central-1\/s3\/aws4_request$/);
    expect(url.searchParams.get("X-Amz-Signature")).toMatch(/^[0-9a-f]{64}$/);
    expect(url.searchParams.get("response-content-disposition")).toBe('attachment; filename="NorseLauncher-0.1.0-osx-arm64"');
  });

  it("signs each object separately", async () => {
    const sign = s3Signer(client, "vaesen-game-builds");
    const windows = new URL((await createDownloadLink(release, "win-x64", sign))!);
    const linux = new URL((await createDownloadLink(release, "linux-x64", sign))!);
    expect(windows.pathname).not.toBe(linux.pathname);
    expect(windows.searchParams.get("X-Amz-Signature")).not.toBe(linux.searchParams.get("X-Amz-Signature"));
  });
});
