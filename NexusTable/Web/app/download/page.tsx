import type { Metadata } from "next";
import { headers } from "next/headers";
import { redirect } from "next/navigation";
import { auth0 } from "@/common/server/auth0";
import { readLatestRelease } from "@/common/server/launcher/bucket";
import { type LauncherRelease, listDownloads } from "@/common/server/launcher/launcher";
import { DownloadPage, DownloadsUnavailable } from "@/modules/download/DownloadPage";

export const metadata: Metadata = {
  title: "Vaesen: download the game",
  description: "The Vaesen launcher for Windows, macOS and Linux.",
};

/** The launcher downloads (the front page of nexus-game.norse.games). Signed-out visitors go to the Discord sign-in and come back. */
export default async function Download() {
  if (!auth0) {
    return <DownloadsUnavailable reason="Sign-in isn't set up on this server (AUTH0_* in .env.local), and the downloads need it." />;
  }
  const session = await auth0.getSession();
  if (!session) {
    redirect("/auth/login?returnTo=/download");
  }

  let release: LauncherRelease | undefined;
  try {
    release = await readLatestRelease();
  } catch (error) {
    console.error("Could not read the launcher release from S3:", error);
    return <DownloadsUnavailable reason="The downloads can't be reached right now. Try again in a little while." />;
  }
  if (!release || release.files.length === 0) {
    return <DownloadsUnavailable reason="No launcher has been published yet." />;
  }

  const requestHeaders = await headers();
  const { downloads, os } = listDownloads(release, {
    userAgent: requestHeaders.get("user-agent"),
    platform: requestHeaders.get("sec-ch-ua-platform"),
    architecture: requestHeaders.get("sec-ch-ua-arch"),
  });

  return (
    <DownloadPage
      version={release.version}
      published={release.published}
      downloads={downloads}
      visitorOs={os}
      userName={session.user.name ?? session.user.nickname}
    />
  );
}
