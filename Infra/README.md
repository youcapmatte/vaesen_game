# Vaesen infrastructure

AWS CDK (TypeScript). Account `851725162772`, region `eu-central-1`.

## The test environment (`VaesenTest`)

What an installed client plays against.

| | |
|---|---|
| API | `https://vaesen-api.norsegamingstudio.com`: Vaesen.Api on ECS Fargate (one task) behind a load balancer |
| Data | DynamoDB table `vaesen-test` (kept if the stack is deleted) |
| Game servers | GameLift alias `vaesen-test`; the fleet behind it is made by `Scripts\DeployServer.bat` |
| Client builds | `Scripts\ReleaseClient.bat` (bucket `vaesen-game-builds` behind CloudFront; not part of this stack) |

The API runs in the **Development** environment: the game still signs in through the dev login, and game servers
have no machine credentials. To keep everyone else out, it asks every caller for a key in the `X-Vaesen-Key` header
(`Access:Key`, `/health` excepted). The key is `ApiAccessKey` in `VaesenGame\Config\DefaultGame.ini`: the game sends
it from there, and this stack reads it from there. It ships inside the client, so it is a gate, not a secret; it
goes away when players sign in with Auth0.

Shipping clients use `LiveApiBaseUrl` from the same file; servers on the fleet get `-ApiBaseUrl=` on their command
line. The editor and Development builds keep using `ApiBaseUrl` (localhost).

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
