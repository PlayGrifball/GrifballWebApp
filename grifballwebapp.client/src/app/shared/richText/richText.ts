/** A post's rich text, as the editor writes it and the server keeps it (RichTextContent): paragraphs and images. */
export interface RichTextDocument {
  type: 'doc';
  content: RichTextBlock[];
}

export type RichTextBlock =
  | { type: 'paragraph', content?: RichTextInline[] }
  | { type: 'heading', attrs: { level: number }, content?: RichTextInline[] }
  | { type: 'bulletList' | 'orderedList', content: { type: 'listItem', content: { type: 'paragraph', content?: RichTextInline[] }[] }[] }
  | { type: 'image', attrs: { src: string, alt?: string } }
  | { type: 'embed', attrs: { provider: EmbedProvider, id: string } }
  | { type: 'siteCard', attrs: { kind: SiteCardKind, id: number } };

export type EmbedProvider = 'youtube' | 'twitchVideo' | 'twitchChannel';
export type SiteCardKind = 'season' | 'team' | 'player' | 'match';

export type RichTextInline =
  | { type: 'hardBreak' }
  | { type: 'text', text: string, marks?: RichTextMark[] };

export type RichTextMark =
  | { type: 'bold' | 'italic' }
  | { type: 'link', attrs: { href: string } }
  | { type: 'textStyle', attrs: { fontSize?: string, fontFamily?: string } };

export interface RichTextOption {
  label: string;
  value: string;
}

/** The text sizes a writer can pick: the server's list (RichTextContent.FontSizes). */
export const FONT_SIZES: readonly RichTextOption[] = [
  { label: 'Small', value: '0.8rem' },
  { label: 'Large', value: '1.25rem' },
  { label: 'Larger', value: '1.5rem' },
  { label: 'Heading', value: '2rem' },
  { label: 'Huge', value: '3rem' },
];

/** The fonts a writer can pick: the server's list (RichTextContent.FontFamilies). */
export const FONT_FAMILIES: readonly RichTextOption[] = [
  { label: 'Rajdhani', value: 'Rajdhani, sans-serif' },
  { label: 'Share Tech Mono', value: "'Share Tech Mono', monospace" },
  { label: 'Arial', value: 'Arial, Helvetica, sans-serif' },
  { label: 'Georgia', value: 'Georgia, serif' },
  { label: 'Times New Roman', value: "'Times New Roman', Times, serif" },
  { label: 'Courier New', value: "'Courier New', Courier, monospace" },
];

/** The images a post takes (BlogImage): their types, and the largest in bytes. */
export const IMAGE_TYPES: readonly string[] = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];
export const MAX_IMAGE_BYTES = 5 * 1024 * 1024;

/** The headings a writer can pick (RichTextContent.MaxHeadingLevel). */
export const HEADING_LEVELS = [1, 2, 3] as const;

/** What each kind of card is called. */
export const SITE_CARD_LABELS: Record<SiteCardKind, string> = { season: 'Season', team: 'Team', player: 'Player', match: 'Match' };

/** What each provider is called. */
export const EMBED_LABELS: Record<EmbedProvider, string> = { youtube: 'YouTube video', twitchVideo: 'Twitch video', twitchChannel: 'Twitch channel' };

const EMBED_ID: Record<EmbedProvider, RegExp> = {
  youtube: /^[A-Za-z0-9_-]{11}$/,
  twitchVideo: /^\d{1,15}$/,
  twitchChannel: /^\w{3,25}$/,
};

/** Whether `id` is one `provider` gives (RichTextEmbeds.IsValid). */
export function isEmbedId(provider: EmbedProvider, id: string): boolean {
  return provider in EMBED_ID && EMBED_ID[provider].test(id);
}

const TWITCH_PAGES = new Set(['videos', 'directory', 'downloads', 'jobs', 'turbo', 'settings', 'subscriptions', 'p', 'search']);
const YOUTUBE_PATHS = ['embed', 'shorts', 'live', 'v'];

type Video = { provider: EmbedProvider, id: string };

function youTubeVideo(host: string, url: URL, parts: string[]): Video | null {
  if (host === 'youtu.be')
    return { provider: 'youtube', id: parts[0] ?? '' };
  if (parts[0] === 'watch')
    return { provider: 'youtube', id: url.searchParams.get('v') ?? '' };
  return YOUTUBE_PATHS.includes(parts[0]) ? { provider: 'youtube', id: parts[1] ?? '' } : null;
}

function twitchVideo(parts: string[]): Video | null {
  if (parts[0] === 'videos')
    return { provider: 'twitchVideo', id: parts[1] ?? '' };
  return parts.length === 1 && !TWITCH_PAGES.has(parts[0].toLowerCase()) ? { provider: 'twitchChannel', id: parts[0] } : null;
}

/** The video a YouTube or Twitch address is: a video, a short, a live stream, a Twitch VOD or a Twitch channel. */
export function parseVideoUrl(text: string): Video | null {
  const url = URL.parse(text.trim()) ?? URL.parse('https://' + text.trim());
  if (url?.protocol !== 'https:' && url?.protocol !== 'http:')
    return null;
  const host = url.hostname.replace(/^(www|m)\./, '');
  const parts = url.pathname.split('/').filter(Boolean);
  let found: Video | null = null;
  if (host === 'youtu.be' || host === 'youtube.com' || host === 'youtube-nocookie.com')
    found = youTubeVideo(host, url, parts);
  else if (host === 'twitch.tv')
    found = twitchVideo(parts);
  return found && isEmbedId(found.provider, found.id) ? found : null;
}

const SITE_PAGES: [RegExp, SiteCardKind][] = [
  [/^\/season\/\d+\/team\/(\d+)(?:\/|$)/, 'team'],
  [/^\/season\/(\d+)(?:\/|$)/, 'season'],
  [/^\/profile\/(\d+)(?:\/|$)/, 'player'],
  [/^\/seasonmatch\/(\d+)(?:\/|$)/, 'match'],
];

/** The page of the site an address (or a path) is, for a card: a season, a team, a player or a season match. */
export function parseSiteUrl(text: string): { kind: SiteCardKind, id: number } | null {
  const path = (URL.parse(text.trim())?.pathname ?? text.trim()).split(/[?#]/)[0];
  for (const [pattern, kind] of SITE_PAGES) {
    const id = Number(pattern.exec(path)?.[1]);
    if (id > 0 && Number.isSafeInteger(id))
      return { kind, id };
  }
  return null;
}

/** The longest a link's address can be (RichTextContent.MaxAttributeLength). */
const MAX_LINK_LENGTH = 2000;

/** An absolute web address or a path on this site: what the server keeps as a link (RichTextContent.IsLinkable). */
export function isLinkable(href: string): boolean {
  if (href.length > MAX_LINK_LENGTH || /[\s\\\p{Cc}]/u.test(href))
    return false;
  return href.startsWith('/') ? !href.startsWith('//') : /^https?:\/\/[^/]/i.test(href) && URL.canParse(href);
}

/** The offered option a style's value is, however the browser quoted it; null for one not offered. */
export function offered(options: readonly RichTextOption[], value: string): string | null {
  const unquoted = (text: string) => text.replace(/["']/g, '');
  return options.find(option => unquoted(option.value) === unquoted(value))?.value ?? null;
}

/** The document a post's content holds; an empty one for content that can't be read. */
export function parseDocument(content: string): RichTextDocument {
  try {
    const parsed = JSON.parse(content) as RichTextDocument;
    if (parsed?.type === 'doc' && Array.isArray(parsed.content))
      return parsed;
  } catch {
    // Not JSON: nothing to show
  }
  return { type: 'doc', content: [] };
}
