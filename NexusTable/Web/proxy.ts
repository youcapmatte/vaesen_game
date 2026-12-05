import type { NextRequest } from "next/server";
import { NextResponse } from "next/server";
import { auth0 } from "@/common/server/auth0";

export const config = {
  matcher: ["/((?!_next/static|_next/image|favicon.ico|.*\\.(?:svg|png|jpg|jpeg|gif|webp|woff2?)).*)"],
};

/** The host name that serves only the game's download page (nexus-game.norse.games). Unset: no such host. */
const downloadHost = process.env.DOWNLOAD_HOST?.trim().toLowerCase();

/**
 * Runs Auth0's routes (/auth/*) and keeps its session rolling. Without Auth0 configured it does nothing.
 * On the download host, everything but the download page and the sign-in routes leads to the download page.
 */
export default async function proxy(request: NextRequest) {
  const path = request.nextUrl.pathname;
  const onDownloadPage = path === "/download" || path.startsWith("/download/");
  const host = request.headers.get("host")?.split(":")[0].toLowerCase();

  if (downloadHost && host === downloadHost && !onDownloadPage && !path.startsWith("/auth/")) {
    // Built from the Host header: behind the load balancer request.url has the container's address, not the public one.
    const scheme = request.headers.get("x-forwarded-proto")?.split(",")[0].trim() || request.nextUrl.protocol.replace(":", "");
    return NextResponse.redirect(`${scheme}://${request.headers.get("host")}/download`, 307);
  }

  const response = auth0 ? await auth0.middleware(request) : NextResponse.next();

  response.headers.set("x-content-type-options", "nosniff");
  response.headers.set("x-frame-options", "SAMEORIGIN");
  if (onDownloadPage) {
    // Ask the browser whether a Mac is Apple silicon or Intel; it tells us from the next request on.
    response.headers.set("accept-ch", "Sec-CH-UA-Arch");
  }
  return response;
}
