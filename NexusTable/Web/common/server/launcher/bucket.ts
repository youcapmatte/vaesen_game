import { GetObjectCommand, S3Client } from "@aws-sdk/client-s3";
import { getSignedUrl } from "@aws-sdk/s3-request-presigner";
import { type LauncherRelease, parseRelease, type SignGet } from "./launcher";

/**
 * Where the launcher files are: the game builds' bucket, under their own prefix. The bucket is private, so the
 * server needs AWS credentials that may read {prefix}/*: the task role on AWS, AWS_PROFILE locally.
 */
export const launcherSettings = {
  bucket: process.env.LAUNCHER_BUCKET || "vaesen-game-builds",
  prefix: (process.env.LAUNCHER_PREFIX || "launcher").replace(/^\/+|\/+$/g, ""),
  region: process.env.LAUNCHER_REGION || "eu-central-1",
};

/** A presigner for GETs on one bucket. The tests call this with a client that has made-up credentials. */
export function s3Signer(client: S3Client, bucket: string): SignGet {
  return ({ key, expiresIn, contentDisposition }) =>
    getSignedUrl(client, new GetObjectCommand({ Bucket: bucket, Key: key, ResponseContentDisposition: contentDisposition }), { expiresIn });
}

let client: S3Client | undefined;

function s3(): S3Client {
  client ??= new S3Client({ region: launcherSettings.region });
  return client;
}

export const signLauncherGet: SignGet = (request) => s3Signer(s3(), launcherSettings.bucket)(request);

/** The release in latest.json, or undefined when no launcher has been published yet. */
export async function readLatestRelease(): Promise<LauncherRelease | undefined> {
  try {
    const object = await s3().send(new GetObjectCommand({ Bucket: launcherSettings.bucket, Key: `${launcherSettings.prefix}/latest.json` }));
    return parseRelease((await object.Body?.transformToString()) ?? "", launcherSettings.prefix);
  } catch (error) {
    if ((error as { name?: string }).name === "NoSuchKey") {
      return undefined;
    }
    throw error;
  }
}
