/**
 * A run of a chat reply: plain text, the site's page it names (a path the router opens), or a player's picture the site keeps (its
 * address); any of them in bold.
 */
export interface ChatPart {
  text: string;
  link?: string;
  image?: string;
  /** What the picture shows, for a screen reader ("Player halo emblem"). */
  alt?: string;
  /** The model wrote it between ** and ** (Markdown's bold). */
  bold?: boolean;
}

const id = '\\d{1,9}';
const guid = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}';

/**
 * The site's pages a reply may link to: the ones `get_site_link` gives (UrlService), and no other path, so words the model
 * wrote (or text from elsewhere that it repeated) never become a link to anywhere else on the site.
 */
const pages = [
  'seasons', 'leaderboards', 'late-league', `late-league/${id}`, `season/${id}`, `season/${id}/signups`, `season/${id}/draft`,
  `season/${id}/playergrades`, `season/${id}/team/${id}`, `history/team/${id}`, `seasonmatch/${id}`, `match/${guid}`, `profile/${id}`, `xbox/\\d{1,20}`,
];

// The pictures `get_player_image` gives (the API's own endpoints), and no other address, so a reply never loads an image from elsewhere
const pictures = 'api/users/\\d{1,9}/(?:spartan-headshot|halo-emblem|gamer-picture)';

// Not part of a longer word, address or path: nothing before it but a space or opening mark, nothing after it that continues it
const sitePath = new RegExp(`(?<![\\w/:.-])/(?:${pictures}|${pages.join('|')})(?![\\w/-])`, 'g');

/**
 * <paramref name="text"/> split into plain text, the site's pages it names and the pictures it shows, in order: what it marks
 * bold with paired ** flagged so, without the asterisks. No other Markdown is read, and the parts are only ever shown as text.
 */
export function chatParts(text: string): ChatPart[] {
  const parts: ChatPart[] = [];
  let from = 0;
  let search = 0;
  for (let open = text.indexOf('**'); open >= 0; open = text.indexOf('**', search)) {
    const close = text.indexOf('**', open + 2);
    if (close < 0) break;
    const inner = text.slice(open + 2, close);
    if (!isBold(inner)) {
      search = open + 1;
      continue;
    }
    parts.push(...pathParts(text.slice(from, open)), ...pathParts(inner).map(part => ({ ...part, bold: true })));
    from = search = close + 2;
  }
  parts.push(...pathParts(text.slice(from)));
  return parts;
}

/** Whether what lies between two ** is bold: words on one line, with no space or further asterisk against either mark. */
function isBold(inner: string): boolean {
  return inner !== '' && inner === inner.trim() && !inner.includes('\n') && !inner.startsWith('*') && !inner.endsWith('*');
}

/** <paramref name="text"/> split at the site's pages and pictures it names. */
function pathParts(text: string): ChatPart[] {
  const parts: ChatPart[] = [];
  let from = 0;
  for (const match of text.matchAll(sitePath)) {
    if (match.index > from) parts.push({ text: text.slice(from, match.index) });
    parts.push(match[0].startsWith('/api/') ? { text: match[0], image: match[0], alt: altOf(match[0]) } : { text: match[0], link: match[0] });
    from = match.index + match[0].length;
  }
  if (from < text.length) parts.push({ text: text.slice(from) });
  return parts;
}

/** "Player halo emblem" for a picture's address. */
function altOf(path: string): string {
  return `Player ${path.slice(path.lastIndexOf('/') + 1).replace('-', ' ')}`;
}
