// Site configuration. Fill these values before enabling online sales.
// Leave priceId empty until a dedicated ScimKit Commercial Standard price
// exists in Paddle; while it is empty the Buy buttons stay hidden and a
// "sales are opening soon" message is shown instead.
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
    priceId: "" // ScimKit Commercial Standard Paddle price ID (pri_...); set after creating the ScimKit product
  },
  termsVersion: "2026-12-30",
  licenseVersion: "2026-12-30",
  termsHash: "d331b529788a35e61f82a3feea39a5def716515f640a9c76d5ec668341edc25e",
  licenseHash: "d0bd558d03158c57ecbc857744088c0b15e4c305e42d99cc013a5c3e7a8ea077",
  salesEmail: "sales@codeblinders.dev",
  supportEmail: "support@codeblinders.dev"
};
