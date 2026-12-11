# What the launcher, the API and the Nexus site agree on

JSON, camelCase. Times are ISO 8601 in UTC. Languages: `en` (the texts themselves) and, in `translations`, `sv`, `nb`, `da`, `de`.

## On the update host (bucket `vaesen-game-builds`)

Everything under `launcher/` is private (CloudFront is denied it); the rest is public through CloudFront.

`news/{gameId}.json` (public; `gameId` is a catalog id, or `launcher` for the launcher itself), newest first, at most 30:

    { "formatVersion": 1, "entries": [ {
        "id": "vaesen-0.9.0", "version": "0.9.0", "published": "2026-12-11T15:19:00Z",
        "title": "…", "summary": "…", "items": [ "…" ],
        "picture": "news/pictures/{sha256}.jpg" | null,          null: the launcher shows its built-in picture
        "translations": { "sv": { "title": "…", "summary": "…", "items": [ "…" ] } } } ] }

`status.json` (public), absent means all is well:

    { "formatVersion": 1, "state": "ok" | "maintenance" | "down", "message": "…", "until": time | null,
      "updated": time, "translations": { "sv": "…" } }

`launcher/news-source/{gameId}/{version}.json` (private), written by the release scripts, read by the Nexus API, which
has Claude write the entry:

    { "gameId": "vaesen", "version": "0.9.0", "published": time, "commit": "sha", "previousCommit": "sha" | null,
      "previousVersion": "0.8.0" | null, "commits": [ { "sha": "…", "subject": "…", "body": "…" } ] }

`launcher/news/{gameId}/{version}.json` (private): the entry as the Nexus keeps it, also hidden ones.

`launcher/reports/{reportId}/report.json` and `logs.zip` (private): problem reports, see below.

## The API: the launcher's routes (a player's own token, no access key)

All answers are `{ success, result, errorMessage, errorCode }`.

`GET api/account`:

    { "norseId", "email", "emailVerified", "createdAt", "twoStep": bool, "twoStepAvailable": bool,
      "managed": bool,                    false: the API has no Auth0 management access; e-mail, two-step, sign-out everywhere and deletion are off
      "norseIdChangeableAt": time | null, null: now
      "leadsGuilds": [ { "id", "name", "members": n } ] }       guilds that stop the account from being deleted

- `PUT api/account/norse-id` `{ norseId }` -> the view. Codes: `invalid`, `username_taken`, `too_soon` (30 days between changes).
- `PUT api/account/email` `{ email, password }` -> the view. Codes: `invalid`, `email_taken`, `wrong_password`, `not_configured`. Auth0 mails the new address a link to confirm.
- `PUT api/account/two-step` `{ enabled, password }` -> the view. Same codes. On: the next sign-in asks to set up an authenticator app. Off: the authenticators are removed.
- `POST api/account/sign-out-everywhere` `{ password }` -> true.
- `POST api/account/delete` `{ password, norseId }` -> true. Codes: `wrong_password`, `invalid` (the NorseID typed is not theirs), `leads_guilds`, `not_configured`.
- `GET api/account/data` -> everything kept about the account, as JSON.

Problem reports: `POST api/support/reports` `{ gameId, gameVersion, launcherVersion, platform, description, hasLogs }`
-> `{ id, uploadUrl | null }`. The launcher then sends the zip with `PUT uploadUrl`, `Content-Type: application/zip`, at most 25 MB.

Gifts and codes:

- `POST api/store/gifts/checkout` `{ productId, termsVersion, friendAccountId | null }` -> as `POST api/store/checkout`, and confirmed the same way
  (`api/store/purchases/{id}/confirm`). Only games and mysteries, not the subscription. To a friend: it is theirs when it is paid, and they get a
  notification; if they own it by then, or no friend was named, the buyer gets a code. Codes: `not_friends`, `friend_owns_it`, `not_giftable`.
- `GET api/store/gifts` -> `[ { "id", "productId", "productName", "code" | null, "to" | null, "state": "Unused" | "Used" | "Given" | "Refunded", "bought": time, "usedBy" | null } ]`
- `POST api/store/codes/redeem` `{ code }` -> `{ productId, productName }`. Codes: `code_unknown`, `code_used`, `already_owned`, `too_many_tries`.

Friends, on each friend in the list: `"canJoin": bool` (in the game's world, and the caller could go there) and
`"invitedYou": { "gameId", "at" } | null`.

- `POST api/friends/{accountId}/invite` `{ gameId }` -> the friends view. The friend gets a notification. Lasts an hour.
- `DELETE api/friends/{accountId}/invite` -> the friends view: no thanks.

The launcher starts the game with `-JoinFriend={accountId}`; the game takes the player to the friend.
Notification kinds new with this: `GameInvite`, `Gift`. Launchers before this must not fail on them.

The launcher sends `X-Norse-Launcher: {version}` on every call from this version on. Earlier launchers send nothing and
cannot read a notification kind they do not know, so the API leaves `GameInvite` and `Gift` out of what it answers them.

## Updates ahead of time, and test versions

`{game folder}{channel}/{platform}/upcoming.json` (public, no-cache), written by `ReleaseClient.ps1 -ReleaseDate`, removed
by `-Promote` of that version: `{ "formatVersion": 1, "version": "0.11.0", "releaseAt": time }`. The launcher then fetches
the files of `versions/{version}/manifest.json` ahead and keeps them aside until that version is the current one.

A test version is an ordinary build on the channel `test` (`ReleaseClient.ps1 -Channel test -SkipRegister`). The launcher
offers it under the game's options while there is one. No news are written for it.

## The game's own log

A packaged game has no Unreal log (Shipping compiles it out), so it writes the few things that help with a problem to
`Saved/Logs/VaesenReport.log` itself, the session before to `VaesenReport-previous.log`: version, computer, sign-in and entering a
world and how they failed, losing the connection. Never tokens, addresses, names or chat. Problem reports take `Saved/Logs`
and `Saved/Crashes` with them.
