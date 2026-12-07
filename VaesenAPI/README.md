# Vaesen API

Backend for the Vaesen game: accounts, characters, subscriptions and getting players into GameLift worlds.
Same layout as the Redkeep platform: framework libraries hold the code, the API project only starts it.

```
Vaesen.sln
Framework/
  Vaesen.Framework.Core/      Shared infrastructure
    Models/                   ObjectCore + BaseCore (typed ids "account-{guid}", timestamps, soft delete, version), ResultBase<T>
    Data/                     BaseRepository<T> on DynamoDB, DataServiceOptions, table schema, health check
    Security/                 Auth0 options, policies (Player, GameServer, Admin), ISecurityService
    Middleware/               ResultExceptionMiddleware (unhandled errors as ResultBase)
    Api/                      ToActionResult (ResultBase -> HTTP status), [DevelopmentOnly]
    Services/                 CoreServiceExtensions.AddCoreServices
  Vaesen.Framework.Common/    Accounts, guilds, characters, billing, dev login
    Models/ Repositorys/ Services/ Api/ (AccountController, GuildController, CharacterController, GameVersionController, IdentityController, DevController)
    Services/CommonServiceExtensions.AddCommonServices (+ AddDevServices in Development)
  Vaesen.Framework.GameLift/  Worlds and joining them via GameLift
    Models/ Services/ Api/ (SessionController)
    Services/GameLiftServiceExtensions.AddGameLiftServices
  Vaesen.Framework.Mystery/   The mystery engine: canon content, assignment, generation on the Anthropic API, validator
    Content/vaesen/           The Vaesen content pack (creatures, places, levels, conflicts, canonical characters)
    Services/MysteryServiceExtensions.AddMysteryServices; see its README.md
Api/
  Vaesen.Api/                 Program.cs + appsettings: registers the framework libraries and their controllers
Tests/
  Vaesen.Framework.Tests/     Endpoint tests (in-memory stores), mapping tests, store contract tests
  Vaesen.Framework.Mystery.Tests/  Content, assignment, validator, pipeline (scripted model) and Anthropic client tests
Tools/
  Vaesen.Mystery.CaseLab/     Generate and inspect mysteries offline
  Vaesen.Mystery.ContentTool/ Validate, approve and generate canon content
docs/
  DynamoDB.md                 Table design, AWS setup, repositories
```

## Conventions

- **Models** derive from `BaseCore` (`id`, `createdAt`, `createdBy`, `updatedAt`, `updatedBy`, `isDeleted`, `version`) and use Newtonsoft `[JsonProperty("camelCase")]`. Ids come from the class name: `new Account().Id` is `account-{lowercase guid}`, `new Guild().Id` is `guild-{lowercase guid}`.
- **Writes across models** (guild + member accounts, character + guild) go through one store method that commits them in a single DynamoDB transaction.
- **Repositories** derive from `BaseRepository<T>` and expose a store interface (`IAccountStore`) that services depend on.
- **Services** come as `IXService` / `XService` and return `ResultBase<T>`; failures carry an `errorCode` (`not_found`, `invalid`, `conflict`, `username_taken`, ...).
- **Controllers** live in the framework libraries (`[ApiController]`, `[Route("api/...")]`, `[Authorize(Policy = ...)]`) and return `ResultBase<T>` with a matching HTTP status (`this.ToActionResult(result)`).
- **Registration** is one extension method per library (`AddCoreServices`, `AddCommonServices`, `AddGameLiftServices`), called from `Api/Vaesen.Api/Program.cs`.

Every response has the same shape:

```json
{ "success": true, "result": { ... }, "errorMessage": "", "errorCode": null }
```

## Game versions

`Config<GameVersion>` is one document (`config-gameversion`) with every client build released, per platform
(`Win64`, `Mac`, `Linux`). `Config<T>` and `ConfigRepository<T>` (Framework.Core) can hold other one-of-a-kind settings
the same way.

Each release has a `version`, a `releaseDate` (defaults to when it was recorded; a later date schedules it),
`required`, `withdrawn`, `notes` and the build's size. Nothing else is stored: per platform,

- **latest** is the newest release whose date has passed and that is not withdrawn;
- **minimum** is the newest such release that is `required`. Older clients are turned away.

| Endpoint | Who | |
|---|---|---|
| `GET /api/game-version` | anyone | All platforms: latest, minimum, releases |
| `GET /api/game-version/{platform}` | anyone | One platform |
| `POST /api/game-version/{platform}/releases` | admin | Record a release: `{ version, releaseDate?, required, notes, sizeBytes, fileCount }` |
| `PUT /api/game-version/{platform}/releases/{version}` | admin | Change `releaseDate`, `required`, `withdrawn` or `notes` |

The game client sends `X-Vaesen-Platform` and `X-Vaesen-Version` (its ProjectVersion) with every request.
`POST /api/sessions/enter` and `.../join` answer **426** with `errorCode` `update_required` when the version is below
the platform's minimum, or when a minimum exists and the client does not say what it is.

Releases are recorded by `Scripts\ReleaseClient.bat`; see `Launcher\README.md`.

## Deployed test environment

`https://vaesen-api.norsegamingstudio.com` (see `Infra\README.md`). It runs in the Development environment, so the
dev login works, and asks every caller for `Access:Key` in the `X-Vaesen-Key` header (401 `access_key_required`
without it; `/health` is open). Locally `Access:Key` is empty and nothing is asked.

## Running

```powershell
aws sso login --profile vaesen
dotnet run --project .\Api\Vaesen.Api --launch-profile http
```

- http://localhost:5230/docs: interactive API docs (Scalar, Development only). Click **Authentication**, paste a token from `POST /api/dev/login` (`result.accessToken`), and try the player endpoints.
- http://localhost:5230/openapi/v1.json: the OpenAPI document (Development only).
- http://localhost:5230/health: the API is up.
- http://localhost:5230/health/ready: it can also reach DynamoDB.
- `Api/Vaesen.Api/Vaesen.Api.http`: ready-made requests.

```powershell
dotnet test
```
