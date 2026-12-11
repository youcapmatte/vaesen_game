"use client";

import { Box, Button, Center, Code, Group, Stack, Text, Title } from "@mantine/core";
import { IconBrandApple, IconBrandUbuntu, IconBrandWindows, IconDownload } from "@tabler/icons-react";
import { Corners, Divider, SightMark } from "@/common/client/components/Ornament";
import type { LauncherDownload, Os } from "@/common/server/launcher/launcher";

const OS_ICON = { windows: IconBrandWindows, macos: IconBrandApple, linux: IconBrandUbuntu };

function megabytes(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${Math.round(bytes / (1024 * 1024))} MB` : `${Math.max(1, Math.round(bytes / 1024))} kB`;
}

function Frame({ children }: { children: React.ReactNode }) {
  return (
    <Center mih="100vh" p="md">
      <Box className="nx-panel" p={{ base: "xl", sm: 48 }} maw={680} w="100%">
        <Corners />
        <Stack align="center" gap="md" ta="center">
          <Text className="nx-kicker">Norse Games</Text>
          <SightMark size={30} />
          <Title order={1} fz={{ base: 40, sm: 54 }} lh={1}>Norse Launcher</Title>
          <Divider width={260} />
          {children}
        </Stack>
      </Box>
    </Center>
  );
}

/** The launcher for each platform, the visitor's own first. Each button asks the server for a fresh, short-lived link. */
export function DownloadPage({ version, published, downloads, visitorOs, userName }: {
  version: string;
  published?: string;
  downloads: LauncherDownload[];
  visitorOs?: Os;
  userName?: string;
}) {
  const publishedOn = published && !Number.isNaN(Date.parse(published))
    ? new Date(published).toLocaleDateString("en-GB", { day: "numeric", month: "long", year: "numeric", timeZone: "UTC" })
    : undefined;
  const hasUnixFile = downloads.some((d) => d.os !== "windows");

  return (
    <Frame>
      <Text className="nx-flourish" fz="lg" c="var(--nx-parchment-2)" maw={480}>
        Download the launcher. It installs your games, keeps them up to date and starts them.
      </Text>
      <Text fz="sm" c="var(--nx-sepia)" data-testid="launcher-version">
        Launcher version <b>{version}</b>{publishedOn ? `, published ${publishedOn}` : ""}
      </Text>

      <Stack gap="sm" w="100%" mt="sm">
        {downloads.map((download, index) => {
          const Icon = OS_ICON[download.os];
          const yours = download.os === visitorOs;
          return (
            <Group
              key={download.runtime}
              justify="space-between"
              wrap="nowrap"
              p="sm"
              ta="left"
              style={{ border: `1px solid ${yours ? "var(--nx-gold)" : "var(--nx-gold-dim)"}`, borderRadius: 4 }}
            >
              <Group gap="sm" wrap="nowrap">
                <Icon size={30} stroke={1.3} color="var(--nx-gold)" />
                <Box>
                  <Text fw={600}>{download.label}</Text>
                  <Text fz="xs" c="var(--nx-sepia)">
                    {download.detail} · {megabytes(download.size)}{yours && index === 0 ? " · your computer" : ""}
                  </Text>
                </Box>
              </Group>
              <Button
                component="a"
                href={`/download/${download.runtime}`}
                color={yours && index === 0 ? "blood" : "gold"}
                variant={yours && index === 0 ? "filled" : "light"}
                leftSection={<IconDownload size={18} />}
              >
                Download
              </Button>
            </Group>
          );
        })}
      </Stack>

      {hasUnixFile && (
        <Text fz="xs" c="var(--nx-sepia)" maw={520}>
          On macOS and Linux the download is one file. Make it runnable before the first start:{" "}
          <Code>chmod +x NorseLauncher-{version}-*</Code>
        </Text>
      )}
      {userName && <Text fz="xs" c="var(--nx-sepia)">Signed in as {userName}</Text>}
    </Frame>
  );
}

export function DownloadsUnavailable({ reason }: { reason: string }) {
  return (
    <Frame>
      <Text className="nx-flourish" fz="lg" c="var(--nx-parchment-2)" maw={480}>{reason}</Text>
    </Frame>
  );
}
