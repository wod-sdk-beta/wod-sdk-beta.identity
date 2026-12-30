# Hosted pages and console

How `apps/web` behaves, where one line beside the member cannot say it.

## Hosted pages

- One layout keeps the instance's theme, background, brand and card mounted while people move between pages; the card's
  body swaps with a fade and a height animation, and the sign-in declaration loads there once.
- The background is a same-origin path or an HTTPS URL, else the theme's own backdrop.
- A plain click on a link to another hosted page navigates in the app. A modified click, a new-tab target, a download and
  any link that leaves the hosted pages keep the browser's behavior.
- Someone already signed in continues to the return URL, the page showing only a loading state; a failed session read
  shows the methods. A return URL that asks for a fresh sign-in shows them at once. Signing out happens in the console.
- A fresh sign-in is asked by the server's sealed `freshSignInParameter` marker, or by `prompt=login` or `max_age` from a
  host that passes them through.
- A one-time token is read from the fragment, or from an older link's query, and then leaves the address bar and the
  history entry.

## Sign-in and sign-up

- A password that breaks the current rules is changed first, with the sign-in's ticket, and then signs in anew.
- The forgot-password link shows only while the instance takes emails.
- With trusted contacts on, the phone method asks where the code goes and lists the accounts a contact can sign in as.
- An invitation link names the organization and role, then offers the methods carrying its token, or joins a signed-in
  person at once. The phone method verifies the phone in Telegram, or by the trusted contact the link names.
- Without a token the page offers the email form while sign-up is open and the instance takes emails, the phone method on
  an open phone-only instance, and else says sign-up is by invitation.

## Account security

- A block whose route the service lacks stays out, and a phone-only instance has no password to change.

## Console

- The console shows a loading state until the session resolves. Nobody signed in goes to the sign-in page and comes back;
  a person with neither an instance role nor a managed organization sees only that, with a way to sign out.
- The shell holds a top bar (brand, person, roles, account menu) and a sidebar that folds into a drawer below `lg`.
- The service reads roles and organizations on every request, and every move between pages reads the session again, so a
  grant or revoke shows without a new sign-in. A failed re-read keeps the session on screen.
- The sidebar unfolds the organization on screen by itself; the others stay folded until picked.
- The service refuses an organization from anyone but an instance admin, reading the role live. A taken or invalid name
  or handle shows under its field, any other refusal above the button.
- An invited phone comes from the countries phone sign-in allows, and invitations are made here, never from the host CLI.
- The console draws its own glyphs, as the fe sdk exposes no icon set and the pages load no third-party assets.
- `/theme.js` is a same-origin file rather than an inline script, so a strict CSP needs no hash.
