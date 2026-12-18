# Accounts and families

## Joining

First setup creates the instance admin and their first family. Public registration then closes. A caregiver has one account and may belong to several families. The baby switcher spans those memberships and selects one baby at a time.

| Invitation | Who can create, list and revoke | On acceptance |
| --- | --- | --- |
| Join a family | Any current member of that family | Adds membership in that family |
| Create a family | Instance admin | Requires a family name and makes the recipient its admin |

Share the private link directly or use email when [SMTP](../../README.md#password-reset-by-email-optional) is configured. Email delivers the link. Anyone holding it can use it. Only its token hash is stored. Links expire after seven days and are single-use.

Signed-out recipients can register or log in and return to the invitation. Signed-in recipients review and accept with the current account. Cancelling leaves the link unused. Already belonging to the target family returns a conflict without consuming the invitation. Unknown links return 404, unavailable links 410. Ask for a fresh invitation after expiry, use, revocation or removal from a family.

## Authority and deletion

Members can log and edit activities and maintain baby profiles. Profiles include name, birth date, sex (including unspecified) and optional birth measurements. Only the family admin can rename the family, delete a baby or remove another member. Each family has one admin with no transfer action. Removing membership cuts off that family's access.

The instance admin manages accounts, reset links and new-family invitations. That role alone gives no family access. There is no account disable action. The instance admin cannot delete their own account. When a non-instance-admin deletes their account, Nala removes their memberships and deletes families they administer, including those families' data. Surviving entries in other families remain.

## Signing in and recovering access

Password sign-in remains available, including during invitation and integration consent. For a forgotten password use a reset link from the instance admin or request one by email when enabled. A reset does not change an external identity link.

With the [optional Authentik pilot](../../README.md#authentik-sign-in-pilot), first log in locally, start linking under Settings → Account, prove the local password, authenticate freshly upstream and confirm the accounts. Subsequent explicit Authentik sign-in opens the same Nala account. An unmatched identity gives no access. Return to password sign-in for recovery. SSO cannot accept invitations, register users or assign roles.

Sign-out ends the local session. An upstream session can persist. With the pilot enabled, offline logout locks the tab pending retry. If another account has taken over the browser session, the retry leaves both sessions and queues alone. Continuing reloads identity. See [session and recovery invariants](../architecture/application.md).
