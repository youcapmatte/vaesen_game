/**
 * Auth0 post-login Action "Vaesen two-step sign-in": whoever turned two-step sign-in on in the launcher is asked for a
 * code from their authenticator app, every time they type their password. The first time they are shown the code to
 * scan. Put in the tenant by Scripts/Aws/SetupAuth0Accounts.ps1; the flag is set by the API (Auth0IdentityProvider.TwoStepFlag).
 */
exports.onExecutePostLogin = async (event, api) => {
  // A launcher that is signed in already asks for new tokens every hour. Nobody is there to type a code then.
  if (event.transaction?.protocol === 'oauth2-refresh-token') {
    return;
  }

  if (event.user.app_metadata?.two_step === true) {
    api.multifactor.enable('any', { allowRememberBrowser: false });
  }
};
