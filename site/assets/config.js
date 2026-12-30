// Site configuration for the ScimKit Commercial Standard checkout.
// Paddle priceId is the dedicated ScimKit Commercial Standard annual price
// ($199/year). Keep it aligned with infra/paddle-worker/wrangler.toml.
//
// Paddle Billing (Paddle.js) is loaded only when the visitor clicks
// "Continue to payment" and only after all confirmation checkboxes are ticked.
// The acceptance metadata (document versions and SHA-256 hashes, timestamp,
// checkout reference, purchaser confirmation and source) is sent as customData
// on the Paddle transaction so it can be recorded in the license register.
// After any change to site/terms.html or LICENSE-COMMERCIAL.md, run
// scripts/update-legal-hashes.ps1 to refresh termsHash and licenseHash.
window.SCIMKIT_CONFIG = {
  paddle: {
    environment: "sandbox", // TEMPORARY SANDBOX TEST - restore "production" after testing
    clientToken: "test_dd6c1b83a8f2b3ff7694c3f3bae", // Paddle sandbox client-side token
    priceId: "pri_01mb3pa7tz0q3g5j15hx481hst" // ScimKit Commercial Standard $199/year sandbox price
  },
  termsVersion: "2026-12-30",
  licenseVersion: "2026-12-30",
  termsHash: "d331b529788a35e61f82a3feea39a5def716515f640a9c76d5ec668341edc25e",
  licenseHash: "d0bd558d03158c57ecbc857744088c0b15e4c305e42d99cc013a5c3e7a8ea077",
  salesEmail: "sales@codeblinders.dev",
  supportEmail: "support@codeblinders.dev"
};
