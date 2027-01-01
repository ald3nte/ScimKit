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
    environment: "production", // "sandbox" or "production"
    clientToken: "live_7ff91de75deba7054ba3b8bed69", // Paddle client-side token (test_... or live_...)
    priceId: "pri_01mb3kgs3wbn2q7b96nv6pxt6c" // ScimKit Commercial Standard $199/year (Paddle price ID)
  },
  termsVersion: "2027-01-01",
  licenseVersion: "2027-01-01",
  termsHash: "5fc8ee3cacf8b1c421cd98f532353f8202ddb7b98c24853c932a2ca323fef334",
  licenseHash: "5760b25f566a1e4de41d5319442f385d03862c8458e7776d36566a265e2bdacf",
  salesEmail: "sales@codeblinders.dev",
  supportEmail: "support@codeblinders.dev"
};
