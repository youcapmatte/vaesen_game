/**
 * The launcher downloads: which files a release has, which one suits the visitor, and the short-lived link to one.
 * Nothing here talks to AWS; bucket.ts does, and the tests give this file a signer of their own.
 *
 * What the bucket holds (written by NexusTable/Infra/publish-launcher.ps1):
 *   {prefix}/latest.json                      the release the download page offers
 *   {prefix}/{version}/{runtime}/{file}       the launcher, one file per runtime
 */

export const RUNTIMES = ["win-x64", "osx-arm64", "osx-x64", "linux-x64"] as const;
export type Runtime = (typeof RUNTIMES)[number];

export type Os = "windows" | "macos" | "linux";

const PLATFORMS: Record<Runtime, { os: Os; label: string; detail: string; extension: string }> = {
  "win-x64": { os: "windows", label: "Windows", detail: "Windows 10 or 11, 64-bit", extension: ".exe" },
  "osx-arm64": { os: "macos", label: "macOS (Apple silicon)", detail: "M1 or later", extension: "" },
  "osx-x64": { os: "macos", label: "macOS (Intel)", detail: "Intel Macs", extension: "" },
  "linux-x64": { os: "linux", label: "Linux", detail: "x86-64", extension: "" },
};

/** How long a download link works. The browser follows it at once, so minutes are plenty. */
export const LINK_LIFETIME_SECONDS = 300;

export interface LauncherFile {
  runtime: Runtime;
  /** The object's key in the bucket. */
  key: string;
  size: number;
  sha256?: string;
}

export interface LauncherRelease {
  version: string;
  published?: string;
  files: LauncherFile[];
}

/** One row of the download page. */
export interface LauncherDownload {
  runtime: Runtime;
  os: Os;
  label: string;
  detail: string;
  size: number;
  sha256?: string;
  /** The name the browser saves it under. */
  fileName: string;
}

export function isRuntime(value: string): value is Runtime {
  return (RUNTIMES as readonly string[]).includes(value);
}

function trimSlashes(value: string): string {
  return value.replace(/^\/+|\/+$/g, "");
}

// A version is one path segment: no slashes, no "..".
const VERSION = /^[0-9A-Za-z][0-9A-Za-z.+_-]{0,63}$/;

/**
 * Reads latest.json. A file is kept only if its runtime is known and its key lies under
 * {prefix}/{version}/{runtime}/, so a wrong or tampered manifest can't get a link signed for anything else in the bucket.
 */
export function parseRelease(json: string, prefix: string): LauncherRelease {
  let raw: unknown;
  try {
    raw = JSON.parse(json.replace(/^﻿/, ""));
  } catch {
    throw new Error("The launcher manifest isn't valid JSON.");
  }
  const manifest = raw as { version?: unknown; published?: unknown; files?: unknown };
  if (typeof manifest?.version !== "string" || !VERSION.test(manifest.version) || manifest.version.includes("..")) {
    throw new Error("The launcher manifest has no usable version.");
  }

  const version = manifest.version;
  const files: LauncherFile[] = [];
  for (const entry of Array.isArray(manifest.files) ? manifest.files : []) {
    const { runtime, key, size, sha256 } = (entry ?? {}) as Record<string, unknown>;
    if (typeof runtime !== "string" || !isRuntime(runtime) || typeof key !== "string") {
      continue;
    }
    const folder = `${trimSlashes(prefix)}/${version}/${runtime}/`;
    const name = key.startsWith(folder) ? key.slice(folder.length) : "";
    if (!name || name.includes("/") || name.includes("\\") || name.includes("..") || files.some((f) => f.runtime === runtime)) {
      continue;
    }
    files.push({
      runtime,
      key,
      size: typeof size === "number" && size >= 0 ? size : 0,
      sha256: typeof sha256 === "string" && /^[0-9a-f]{64}$/i.test(sha256) ? sha256.toLowerCase() : undefined,
    });
  }

  return { version, published: typeof manifest.published === "string" ? manifest.published : undefined, files };
}

/** What the browser tells us about the visitor's machine: the User-Agent, and the client hints when it sends them. */
export interface VisitorHints {
  userAgent?: string | null;
  /** Sec-CH-UA-Platform, e.g. "macOS" (with its quotes). */
  platform?: string | null;
  /** Sec-CH-UA-Arch, e.g. "arm". Only sent by browsers that were asked for it. */
  architecture?: string | null;
}

export function detectOs({ userAgent, platform }: VisitorHints): Os | undefined {
  const hint = (platform ?? "").replace(/"/g, "").toLowerCase();
  const agent = (userAgent ?? "").toLowerCase();
  if (hint === "windows" || agent.includes("windows")) {
    return "windows";
  }
  // Phones and tablets can't run the launcher; an iPad's "Mac OS X" must not count as a Mac.
  if (/android|iphone|ipad|ipod/.test(agent) || hint === "android" || hint === "ios") {
    return undefined;
  }
  if (hint === "macos" || agent.includes("mac os x") || agent.includes("macintosh")) {
    return "macos";
  }
  if (hint === "linux" || hint === "chrome os" || agent.includes("linux") || agent.includes("cros")) {
    return "linux";
  }
  return undefined;
}

/**
 * The runtimes with the visitor's own first. Browsers on a Mac report "Intel" on every Mac, so without the
 * architecture hint Apple silicon goes first: it is what Macs have shipped with since 2020.
 */
export function orderRuntimes(hints: VisitorHints): { runtimes: Runtime[]; os?: Os } {
  const os = detectOs(hints);
  const intelMac = (hints.architecture ?? "").replace(/"/g, "").toLowerCase() === "x86";
  const rank = (runtime: Runtime) => {
    if (PLATFORMS[runtime].os !== os) {
      return 2;
    }
    return runtime === "osx-x64" && !intelMac ? 1 : runtime === "osx-arm64" && intelMac ? 1 : 0;
  };
  // Array.prototype.sort is stable, so the rest keep the order of RUNTIMES.
  return { runtimes: [...RUNTIMES].sort((a, b) => rank(a) - rank(b)), os };
}

/** VaesenLauncher-0.1.0-win-x64.exe: the version and platform are in the name, so two downloads don't get mixed up. */
export function downloadFileName(version: string, runtime: Runtime): string {
  return `VaesenLauncher-${version}-${runtime}${PLATFORMS[runtime].extension}`;
}

/** The download page's rows: the release's files, the visitor's platform first. Runtimes without a file are left out. */
export function listDownloads(release: LauncherRelease, hints: VisitorHints): { downloads: LauncherDownload[]; os?: Os } {
  const { runtimes, os } = orderRuntimes(hints);
  const downloads = runtimes.flatMap((runtime) => {
    const file = release.files.find((f) => f.runtime === runtime);
    const { label, detail, os: fileOs } = PLATFORMS[runtime];
    return file
      ? [{ runtime, os: fileOs, label, detail, size: file.size, sha256: file.sha256, fileName: downloadFileName(release.version, runtime) }]
      : [];
  });
  return { downloads, os };
}

/** Signs a GET for one object. bucket.ts passes S3's presigner. */
export type SignGet = (request: { key: string; expiresIn: number; contentDisposition: string }) => Promise<string>;

/**
 * A link to the release's file for one runtime that works for LINK_LIFETIME_SECONDS, or undefined when the release
 * has no such file. The caller must have checked that the visitor is signed in.
 */
export async function createDownloadLink(release: LauncherRelease, runtime: string, sign: SignGet): Promise<string | undefined> {
  const file = isRuntime(runtime) ? release.files.find((f) => f.runtime === runtime) : undefined;
  if (!file) {
    return undefined;
  }
  return sign({
    key: file.key,
    expiresIn: LINK_LIFETIME_SECONDS,
    contentDisposition: `attachment; filename="${downloadFileName(release.version, file.runtime)}"`,
  });
}
