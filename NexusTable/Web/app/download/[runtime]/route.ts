import { auth0 } from "@/common/server/auth0";
import { readLatestRelease, signLauncherGet } from "@/common/server/launcher/bucket";
import { createDownloadLink } from "@/common/server/launcher/launcher";

// The Location is relative where it stays on this site: behind the load balancer the server doesn't know its public address.
function seeOther(location: string) {
  return new Response(null, { status: 303, headers: { Location: location, "Cache-Control": "no-store" } });
}

/**
 * GET /download/{runtime}: sends a signed-in visitor on to a link for that platform's launcher which works for five minutes.
 * The link is made per click, so the page never holds one that could be copied out of its HTML.
 */
export async function GET(_request: Request, { params }: { params: Promise<{ runtime: string }> }) {
  const session = auth0 ? await auth0.getSession() : null;
  if (!session) {
    return seeOther("/auth/login?returnTo=/download");
  }

  const { runtime } = await params;
  try {
    const release = await readLatestRelease();
    const link = release ? await createDownloadLink(release, runtime, signLauncherGet) : undefined;
    return link ? seeOther(link) : new Response("There is no launcher for that platform.", { status: 404 });
  } catch (error) {
    console.error("Could not sign a launcher link:", error);
    return new Response("The download can't be reached right now.", { status: 503 });
  }
}
