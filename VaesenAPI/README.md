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

## The store

What the launcher sells: the game, its mysteries and a yearly subscription, paid for with Stripe Checkout. Code: `StoreController`, `StoreService`, `StripePaymentProvider` and `PurchaseRepository` in `Vaesen.Framework.Common`.

- **Products** are in the `Store:Products` section of `appsettings.json`: an id, a name, a kind (`Game`, `Mystery`, `Adventure` or `Subscription`), the game they belong to, the mystery id for a mystery, and the products that must be owned first (`Requires`, a list: the game, and for a follow-up every mystery it continues). The store refuses to sell a product while one of those is missing. A mystery may have a release date (`ReleasedAt`, with its time zone: `"2027-02-01T12:00:00Z"`); before it the mystery is not in the store. The price is not there. It is the Stripe price whose **lookup key** is the product's `PriceLookupKey`, so a price is changed in Stripe. A product with `ComingSoon` is shown at its `AnnouncedAmount`, needs no price in Stripe, and is refused at checkout (`not_out_yet`): Valhalla and its adventures.
- **A purchase** is its own item in the table (`purchase-{guid}`), found by account through `GSI1` (docs/DynamoDB.md). An account owns a product when it has a `Paid` purchase of it. A paid mystery is also put in the account's `ownedMysteryIds`, which is where travel to a case looks.
- **Who buys** is the Auth0 user of the token. Someone without an account gets one on their first purchase, the same way as on their first sign-in (see Signing in).
- **A payment is recorded** by whichever comes first: Stripe's webhook, or the launcher asking after the buyer has paid. Both may happen; the purchase is recorded once.
- **The terms of purchase** are text files, one per version: `Vaesen.Framework.Common/Terms/purchase-{version}.txt`. `Store:TermsVersion` says which is in force. A payment page is opened only for a buyer who sends that version as accepted, and the purchase stores it (`termsVersion`, `termsAcceptedAt`). New terms are a new file and a new version; a version that has been in use is never changed, because purchases point to it. **The drafts are placeholder text** and has to be replaced before anything is sold for real.
- **Ways to pay** are card, Apple Pay and Google Pay (the last two where the buyer's device has them). `StripePaymentProvider` allows only `card` and hides Link, so other methods switched on in Stripe's dashboard do not show. The two wallets do have to be on there, under Settings > Payment methods: Google Pay was off in the sandbox until 2026-12-10, so check it for the live account too.
- **The subscription** is a recurring Stripe price. A mystery whose `ReleasedAt` falls in a year the subscriber has paid for is theirs to keep, also after the subscription ends. It is given as a purchase of its own (provider `subscription`, amount 0) when the person next opens the store or signs in to the game, however long after. **A mystery without `ReleasedAt` counts as there from the launch**, so every new mystery needs a date. What was paid for is read from the subscription's paid invoices in Stripe; a renewal that was not paid gives nothing until it is.
- **Catching up**: a new subscriber who lacks any mystery that is out pays a one-time fee on top of the first year (`CatchUpLookupKey`, a one-time Stripe price; stored as `catchUp` on the purchase). Earlier mysteries are then theirs at once, except those released less than `CatchUpAfterMonths` (3) months ago: each arrives when it is that old, or can be bought meanwhile. A mystery that a newer one needs comes with that one at the latest. Who owns everything pays the yearly price alone. `GET api/store` gives a subscription's `offer`: the fee, and for each mystery whether it is `Owned`, `Included`, `Later` (with `includedFrom`) or `NotIncluded`. For a subscriber, a mystery they wait for has `includedFrom`.

| Endpoint | Who | What |
|---|---|---|
| `GET api/store` | player | products, prices, and which the caller owns |
| `GET api/store/terms` | anyone | the terms of purchase in force: `{ version, text }` |
| `GET api/store/terms/{version}` | browser | one version of them as a page, linked from the payment page |
| `POST api/store/checkout` `{ productId, acceptedTerms }` | player | opens a payment page: `{ purchaseId, url }` |
| `POST api/store/purchases/{id}/confirm` | player | how the caller's purchase stands |
| `GET api/store/purchases` | player | the caller's paid purchases |
| `POST api/store/gifts/checkout` `{ productId, termsVersion, friendAccountId? }` | player | opens a payment page for a gift: to a friend, or without one a code |
| `GET api/store/gifts` | player | what the caller gave, with the codes and who used them |
| `POST api/store/codes/redeem` `{ code }` | player | gives the caller the code's product: `{ productId, productName }` |
| `POST api/gift-codes` `{ productId, count, campaign }` | admin | makes codes without payment (at most 200 at a time) |
| `GET api/gift-codes/{campaign}` | admin | a campaign's codes and who used them |
| `POST api/store/subscription/portal` | player | opens Stripe's page for cancelling, changing card and receipts: `{ url }` |
| `GET api/accounts/{accountId}/purchases` | admin | every purchase of an account |
| `POST api/store/stripe/webhook` | Stripe | `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.expired`, `customer.subscription.updated`, `customer.subscription.deleted`, `invoice.paid`, `invoice.payment_failed`; checked by signature |
| `GET api/store/checkout/return` | browser | the page the buyer lands on after paying |

Everything under `api/store` is outside the access key: its callers show a sign-in, Stripe's signature, or nothing that matters.

Settings: `Store:Stripe:SecretKey` and `Store:Stripe:WebhookSecret` (in AWS from the Secrets Manager secret named by `stripeKeysSecretArn` in `Infra/cdk.json`), `Store:PublicUrl`, and `Auth0:Domain` so the launcher's tokens can be checked. Without a secret key the store lists its products and sells nothing. Locally: copy the sandbox key and run `$env:Store__Stripe__SecretKey = Get-Clipboard` in the PowerShell window the API is started from; point the launcher at it with `$env:NORSEGAMES_API_URL = "http://localhost:5230/"`. Stripe's webhook cannot reach a local API, so a purchase is recorded when the launcher asks after it.

The subscription's price, its webhook events and the customer portal are set up in Stripe by `Scripts/Aws/SetupStripeSubscription.ps1`, which also changes the price (`-Amount`, in cents) and the catch-up fee (`-CatchUpAmount`). `Store:Stripe:PortalConfiguration` names the portal.

**Gifts** (`StoreService.Gifts.cs`, `GiftRepository`). Games and mysteries can be given, subscriptions and adventures cannot (`not_giftable`).

- **To a friend** it is theirs as soon as it is paid, and they are told (`NotificationKind.Gift`). If they got it some other way while the buyer paid, the buyer gets a code instead.
- **Otherwise a code**: 16 characters drawn from 80 random bits, read back without regard for case, spaces or dashes, and O, I and L as 0 and 1. A person may try 10 in 15 minutes (429 `too_many_tries`).
- **Given once**: the gift and the receiver's purchase (provider `gift`, amount 0) are written in one transaction, so of two who use a code at the same moment one gets `code_used`. Their ids follow from the payment and the receiver, so a payment reported twice, or an API that went down half-way, gives nothing twice and loses nothing. A code whose product the person owns is not spent (`already_owned`).
- **A refund** of the whole payment in Stripe, or a dispute, ends a gift nobody has used. It is asked of Stripe when the code is used and when the buyer looks at their gifts. A used one stays with the receiver.
- **Codes for testers and campaigns**: `Scripts\MakeGiftCodes.bat -Campaign testers-2027 -Count 20 -Live`; with `-List` who has used them.

Not there yet: refunds of what someone bought for themselves (a refund in Stripe does not take the product back), and paying for a follow-up and what it needs in one go. A subscription can give a follow-up to a mystery the player does not own; the launcher says what is missing, but travel to the case does not check it (Docs/Todo-Ownership-Check.md).

## Friends

Friends across every Norse Games game: requests, blocking, messages and who is online. What the launcher's friends list calls. Code: `FriendController`, `FriendService`, `FriendRepository`. A person is found by their **NorseID**, which is the account's `username` (made from the first part of the e-mail address; changed on the launcher's account page).

| | Who | What |
|---|---|---|
| `POST api/friends/sync` `{ playing, idleSeconds }` | player | the list: `{ norseId, status, choice, usersCanAdd, friends, incoming, outgoing, blocked, notifications }`. Also what shows the caller as online |
| `POST api/friends/leave` | player | the launcher closes or signs out: offline at once |
| `POST api/friends/requests` `{ norseId }` | player | asks someone; when they have asked the caller already, the two are friends at once |
| `PUT api/friends/settings` `{ usersCanAdd }` | player | whether others may ask the caller |
| `PUT api/friends/status` `{ status }` | player | how the caller looks to friends: `Online`, `Away`, `Busy` or `Invisible` |
| `POST api/friends/{accountId}/invite` `{ gameId }` | player | asks a friend to come and play |
| `DELETE api/friends/{accountId}/invite` | player | declines the friend's invitation |
| `POST api/friends/{accountId}/accept` | player | says yes to a request |
| `DELETE api/friends/{accountId}` | player | ends a friendship, declines a request or takes one back |
| `PUT`, `DELETE api/friends/{accountId}/block` | player | blocks, unblocks |
| `GET api/friends/{accountId}/messages?before=` | player | 50 messages, oldest first |
| `POST api/friends/{accountId}/messages` `{ text }` | player | sends one (friends only, at most 1000 characters) |
| `POST api/friends/{accountId}/messages/read` | player | the caller has seen them |
| `POST api/friends/notifications/read`, `DELETE api/friends/notifications` | player | the caller has looked at their notifications; empties the list |

- **Notifications** (`Inbox`, the latest 30 per account) are written in the same transaction as what they are about: a friend request, and a yes to one's own. A request that is answered or taken back leaves the list. To add a kind: `NotificationKind`, and what the launcher says for it (`NotificationViewModel`); launchers that do not know a kind leave it out.
- **Two kinds only go to launchers that know them**: `GameInvite` and `Gift` are left out unless the caller sends `X-Norse-Launcher`, because launchers before 0.10.0 cannot read a kind they do not know. They stay in the list for a newer one.
- **Inviting a friend to the game**: the invitation is on the friendship and lasts an hour (`invitedYou`), or until the one who was asked joins or declines. `canJoin` says that the friend is in a world right now that the caller could enter: visible, with a character in it, in a guild the caller belongs to if the world is the guild's, and a mystery the caller owns. It is looked up at most every 15 seconds per friend.
- **Going there** is the game's part: the launcher starts it with `-JoinFriend={accountId}`, and after choosing a character the game calls `POST api/sessions/friends/{accountId}/join` `{ characterId }`, which answers as `enter` does. Besides what `enter` refuses: `not_friends`, `friend_not_in_world`, `other_character_needed` (theirs is of another guild than the world), `character_needed` (none was sent: the game asks once before one is chosen, so that the player hears at once what is in the way), `guild_required`, and `guild_invitation_sent` when the friend asked them to come and may invite to the guild: the invitation then waits in the game. `mystery_required` and the rest are as when travelling.
- **Online** does not come from Auth0: that only knows when someone signed in, not whether they are still there. The sign-in says who is asking, and the launcher asking every ten seconds says that they are here. `Presence.StatusAt` decides: nothing heard for 45 seconds, or a goodbye, is **Offline**; the computer untouched for 10 minutes is **Away**; the rest is **Online**. With the launcher open on several computers the one touched last counts.
- **A status can be chosen** (`StatusChoice`, kept on the presence until the player chooses again): `Online` is the automatic one above, `Away` and `Busy` hold whatever the player does, and `Invisible` looks offline in every way: no game, and last online when they chose it. Someone busy has `status` `Online` and `busy` true, because launchers before 0.9.0 fail on a status they do not know.
- **`usersCanAdd`** on the account, true unless the player turns it off (for someone many would ask): new requests to them fail with `cannot_be_added`. They can still add others, and requests from before still wait for their answer. Guild invitations are not affected.
- **Blocking** is not told: to the one who is blocked the friendship is over, and their new requests look like any that has not been answered.
- **Limits**: 200 friends, 50 unanswered requests, and per person 20 messages in ten seconds and 20 requests a minute (`FriendLimits`, 429 `too_fast`; counted in the API's memory, so per task).

Everything under `api/friends` is outside the access key, because the launcher has none: it must ask for a sign-in.

## Terms for playing

Accepted in the game, on its login screen, and apart from the terms of purchase above. Code: `PlayTermsController`, `PlayTermsService`, `PlayTermsRepository`; in the game `UVaesenTermsWidget` (`WBP_Terms`), opened by `UVaesenLoginWidget` after a sign-in.

- **Agreements are in the table**, one item per published version. Who one is for follows from its key: `game` (everyone; the whole game with its updates so far), `mysteries` (whoever has a mystery: one agreement for all of them, however many), `subscription` (subscribers), or a product's store id for a product that needs rules of its own.
- **Only the newest version counts.** Someone who was away for three versions accepts the third. A published version is never changed or withdrawn, only followed by another.
- **Everything pending is one dialog**: a section per agreement, one scroll, and an Accept button that works once the player has come to the end. Each agreement is stored on its own (`playtermsacceptance-...`: account, version, when).
- **The API is the one that holds the line**: with something pending, a character token (`POST /api/dev/login` with a character) and `POST /api/sessions/enter` answer **403** `play_terms_required`. Travel inside the game does not ask, so nobody is stopped in the middle of playing. As long as nothing has been published, nothing is asked.
- **To publish**: write the text in `Scripts\Terms\{key}.txt` (title on the first line) and run `Scripts\PublishPlayTerms.ps1 -Terms game -Live` (or `-Local`). `-List` shows what is published, `-Account <username>` what a player has accepted. **Release a client that has the dialog first** (from feature/store) and make it required: older clients cannot show the terms, and their players would be turned away.
- **The texts there now are placeholders** and have to be replaced before the game is released.

| Endpoint | Who | What |
|---|---|---|
| `GET api/play-terms/pending` | player | what the caller has to accept, in the order to show it |
| `POST api/play-terms/accept` `{ termsIds }` | player | accepts those; gives what is still pending (a version published meanwhile) |
| `GET api/play-terms` | admin | every version of every agreement |
| `POST api/play-terms` `{ key, title, text }` | admin | publishes the next version |
| `GET api/play-terms/accounts/{accountId}` | admin | what an account has accepted and when, and what is pending |

## Signing in

Players sign in with Auth0, with an e-mail address and a password and nothing else: the Google and Discord connections are switched off for the application. The launcher sends them to Auth0's page in the browser; the game's login screen sends what was typed straight to Auth0 (the password grant, connection `Username-Password-Authentication`). Both use the Auth0 application "Norse Games Launcher" and ask for a token for this API. New players sign up on Auth0's page, which the launcher opens; the game has no sign-up.

`POST /api/identity/sign-in` (a player's token) gives the caller's account. The first time, it asks Auth0 for the person's e-mail address (`/userinfo`) and then:

- gives them the account that address was set aside for, if they have confirmed the address with the mail Auth0 sent them;
- otherwise makes an account named after the part of the address before the @ (digits added if taken, `player-...` if there is nothing usable).

To hand an account from before sign-in to its player, set its address: `PUT /api/accounts/{accountId}/email` with `{"email": "..."}` (back office), or `Scripts\LinkAccount.ps1 -Username <name> -Email <address>`. Do it before that person signs in for the first time: afterwards they already have a new account, and nothing moves a sign-in from one account to another.

Still open in the test environment, which runs as Development: the character token comes from the dev login (`POST /api/dev/login`), and the guild and character endpoints are back-office endpoints that Development leaves open. So the password is checked when logging in, but the API does not yet tie every later call to the person who logged in.

## The player's own account

What the launcher's account page calls. Code: `AccountSettingsController`, `AccountSettingsService`, `IdentityProvider` (Auth0). `api/account` is the caller's own; `api/accounts`, next to it, is the back office's. Both `api/account` and `api/support` are outside the access key and ask for a sign-in.

| Endpoint | What |
|---|---|
| `GET api/account` | NorseID, e-mail address and whether it is confirmed, two-step sign-in, `managed`, when the NorseID can be changed, and the guilds the caller leads with others in them |
| `PUT api/account/norse-id` `{ norseId }` | changes it, once in 30 days (`too_soon`, `username_taken`). Friends, requests, notifications, guilds and invitations follow |
| `PUT api/account/email` `{ email, password }` | changes the address they sign in with; Auth0 mails a link to confirm it (`email_taken`) |
| `PUT api/account/two-step` `{ enabled, password }` | a code from an authenticator app at every sign-in. Off also forgets the app |
| `POST api/account/sign-out-everywhere` `{ password }` | takes back every refresh token. An access token that is out works until it runs out |
| `POST api/account/delete` `{ password, norseId }` | deletes the account |
| `GET api/account/data` | everything kept about the caller, as JSON |

- **The password is asked of Auth0** with the password grant, from the player's own IP address. It is never stored or logged. Ten tries in 15 minutes over all of these (429 `too_many_tries`); a wrong one is `wrong_password`.
- **Rights in Auth0** come from an application of the API's own: `Auth0:Management:ClientId` and `ClientSecret`, made by `Scripts\Aws\SetupAuth0Accounts.ps1`, which lists what it changes and does nothing without `-Apply`. Without them `managed` is false and all but the NorseID and the data answer `not_configured`.
- **Two-step sign-in** is a flag in the user's `app_metadata` and an Auth0 Action (`Scripts/Aws/Auth0/TwoStepSignIn.js`) that asks for the code when it is set. Auth0's free plan has no authenticator apps. `Auth0:Management:TwoStep` says that it is set up; until then `twoStepAvailable` is false and it cannot be turned on.
- **Deleting** goes in this order, and goes on from where it stopped when it is asked for again: nothing happens while they lead a guild with others in it (`leads_guilds`); open payment pages are closed and the subscription is ended at Stripe; guilds with only them go, with their characters; in other guilds they leave, and the characters they made go unless another member is playing one; friendships, messages, notifications, accepted terms and problem reports go; then the person in Auth0; last the account. From the second step on the account can do nothing else (`account_deleted`). **Purchases stay** for the bookkeeping, with the account's id and no name or address. Stripe keeps its own record of the customer.

**Problem reports**: `POST api/support/reports` `{ gameId, gameVersion, launcherVersion, platform, description, hasLogs }` gives `{ id, uploadUrl }`, ten an hour. The report lies as `report.json` in `Support:ReportsBucket` under `launcher/reports/{id}/`, and the launcher puts `logs.zip` next to it with the address it was given (15 minutes). Without a bucket the report is kept in the table only.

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
