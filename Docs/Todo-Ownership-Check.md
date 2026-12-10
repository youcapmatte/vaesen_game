# To do: only owners may play

Decided 2026-12-10 as the step after the launcher's own account forms. Not started.

The protection is the server, not the client: anyone may copy the game's files, but the world lives on our servers,
and they let in only an account that has bought Vaesen. A check inside the client can be patched out; this cannot.

## In order

1. **Make the API know who is calling.** Today the password is checked at login, but in the test environment
   (which runs as Development) the character token comes from the dev login (`POST /api/dev/login`, no proof of who
   asks) and the guild and character endpoints are back-office endpoints that Development leaves open.
   - A character token is given only to the signed-in Auth0 account that plays the character.
   - The game's guild and character calls go through player endpoints that act for the token's account, not for an
     account id in the address.
   - The dev login stays for local work only.
2. **Check ownership at the door.** Entering a world (`POST /api/sessions/enter`) is refused, with a code the game
   can show as "buy Vaesen in the launcher", unless the account owns the product `vaesen` (the store's purchases).
   Mysteries are already checked this way on travel.
   - Travel to a mystery also checks the mysteries it continues (`Requires` in `Store:Products`). Buying is already
     refused without them, but a subscription can give a follow-up to someone who lacks the earlier part.
   - A switch to leave the check off in the test environment until told otherwise.
   - A way to give the game to testers for free (as `Scripts/GrantMystery.bat` does for a mystery).
3. **Keep checking during play.** The game server accepts only a valid, unexpired token from the API and asks for a
   new one before it runs out, so a refund or a ban ends play at the next renewal and not only at the next login.
4. **In the client:** a readable message and nothing more. It is not the protection.

## Terms for playing

Done 2026-12-10 (`VaesenAPI/README.md`, "Terms for playing"): accepted on the game's login screen, once per version,
and checked at the same door ownership will be (the character token and `POST /api/sessions/enter`). What step 1 above
says about the dev login applies to it too: until then, whoever calls the API directly can accept for someone else.

## Open questions

- Must testers own the game at once, or does the check start switched off? (Asked 2026-12-10, not answered.)
- Refunds: a refund in Stripe does not yet take the product back.
