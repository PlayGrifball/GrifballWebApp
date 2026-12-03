/** What the server's code for a failed Xbox sign-in or link (the `xboxError` query parameter) means to the person; null for none. */
export function xboxErrorText(code: string | null | undefined): string | null {
  switch (code) {
    case undefined: case null: case '': return null;
    case 'noProfile': return 'That Microsoft account has no Xbox profile. Sign in with the account you play on.';
    case 'child': return 'That Xbox account is a child account, which needs an adult\'s consent in its Microsoft family settings.';
    default: return 'Xbox sign-in didn\'t finish. Try again.';
  }
}
