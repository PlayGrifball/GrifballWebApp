/** A post's rich text, as the editor writes it and the server keeps it (BlogContent): paragraphs and images. */
export interface RichTextDocument {
  type: 'doc';
  content: RichTextBlock[];
}

export type RichTextBlock =
  | { type: 'paragraph', content?: RichTextInline[] }
  | { type: 'image', attrs: { src: string, alt?: string } };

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

/** The text sizes a writer can pick: the server's list (BlogContent.FontSizes). */
export const FONT_SIZES: readonly RichTextOption[] = [
  { label: 'Small', value: '0.8rem' },
  { label: 'Large', value: '1.25rem' },
  { label: 'Larger', value: '1.5rem' },
  { label: 'Heading', value: '2rem' },
  { label: 'Huge', value: '3rem' },
];

/** The fonts a writer can pick: the server's list (BlogContent.FontFamilies). */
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

/** The longest a link's address can be (BlogContent.MaxAttributeLength). */
const MAX_LINK_LENGTH = 2000;

/** An absolute web address or a path on this site: what the server keeps as a link (BlogContent.IsLinkable). */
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
