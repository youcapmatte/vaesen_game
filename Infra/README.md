# Vaesen infrastructure

AWS CDK (TypeScript). Account `851725162772`, region `eu-central-1`.

## The test environment (`VaesenTest`)

What an installed client plays against.

| | |
|---|---|
| API | `https://vaesen-api.norsegamingstudio.com`: Vaesen.Api on ECS Fargate (one task) behind a load balancer |
| Data | DynamoDB table `vaesen-test` (kept if the stack is deleted) |
| Game servers | GameLift alias `vaesen-test`; the fleet behind it is made by `Scripts\DeployServer.bat` |
| Voice | `wss://vaesen-voice.norsegamingstudio.com`: one LiveKit server on Fargate. Signalling through the load balancer, sound straight to the task (UDP 7882, TCP 7881) |
| NPC director | `https://vaesen-npc.norsegamingstudio.com`: `NpcDirector` on Fargate. Game servers report to it; it joins the voice rooms as the NPCs |
| Client builds | `Scripts\ReleaseClient.bat` (bucket `vaesen-game-builds` behind CloudFront; not part of this stack) |

The API runs in the **Development** environment: the game still signs in through the dev login, and game servers
have no machine credentials. To keep everyone else out, it asks every caller for a key in the `X-Vaesen-Key` header
(`Access:Key`, `/health` excepted). The key is `ApiAccessKey` in `VaesenGame\Config\DefaultGame.ini`: the game sends
it from there, and this stack reads it from there. It ships inside the client, so it is a gate, not a secret; it
goes away when players sign in with Auth0.

Shipping clients use `LiveApiBaseUrl` from the same file; servers on the fleet get `-ApiBaseUrl=` on their command
line. The editor and Development builds keep using `ApiBaseUrl` (localhost).

## The NPC director's keys

The director uses three accounts of yours: Deepgram (hearing), Anthropic (answering) and ElevenLabs (speaking). They
are kept in the secret `vaesen-test/npc-director-keys`, not in this stack. Once, and again when a key changes:

```powershell
Scripts\Aws\SetDirectorKeys.ps1
```

It reads them from `NpcDirector\.env.local`. The stack needs that secret's ARN, in `cdk.json` under `context` as
`directorKeysSecretArn`:

```powershell
aws secretsmanager describe-secret --secret-id vaesen-test/npc-director-keys --query ARN --output text --profile vaesen --region eu-central-1
```

Game servers learn the director's address and key when their fleet is made (`DeployServer.bat`), or, for a fleet
that is already up, with `Scripts\DeployServer.bat -Restart`.

## The players' accounts in Auth0

The launcher's account page needs rights in Auth0 for the API. Once, and again to change something:

```powershell
Scripts\Aws\SetupAuth0Accounts.ps1
```

That only shows what it would change (the list is at the top of the script); `-Apply` does it, saves the secret
`vaesen-test/auth0-management` and puts its ARN in `cdk.json` as `auth0ManagementSecretArn`. Without that the stack
deploys as before and the account page changes only the NorseID. Two-step sign-in needs a paid Auth0 plan.

Problem reports are written to the bucket `vaesen-game-builds` under `launcher/reports/`. The API may write and delete
there and nowhere else in it. CloudFront must keep refusing that folder.

## Deploying

```powershell
aws sso login --profile vaesen
```

```powershell
npm install
```

```powershell
npx cdk deploy VaesenTest --profile vaesen
```

Docker has to be running: the API image is built from `VaesenAPI\Dockerfile`.

Then the game servers and a client:

```powershell
Scripts\PackageServer.bat Linux Development
```

```powershell
Scripts\DeployServer.bat
```

```powershell
Scripts\ReleaseClient.bat -Version 0.2.0 -ApiUrl https://vaesen-api.norsegamingstudio.com
```

## Cost

The fleet's instance (`c5.large`) is billed for every hour it is up, the API's task and load balancer too.
When nobody is testing:

```powershell
Scripts\DeployServer.bat -Stop
```

and `-Start` to bring it back (a few minutes).
