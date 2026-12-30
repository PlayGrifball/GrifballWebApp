import { NgTemplateOutlet } from '@angular/common';
import { afterNextRender, ChangeDetectionStrategy, Component, computed, effect, inject, Injector, input, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EmbedProvider, parseDocument, RichTextBlock, RichTextInline, SiteCardKind } from '../richText';
import { RichTextCardComponent } from '../richTextCard/richTextCard.component';
import { RichTextEmbedComponent } from '../richTextEmbed/richTextEmbed.component';

/** A run of a paragraph as the page draws it: a line break, or text with its marks. */
export interface Run {
  lineBreak: boolean;
  text: string;
  bold: boolean;
  italic: boolean;
  href: string | null;
  fontSize: string | null;
  fontFamily: string | null;
}

/** A block as the page draws it. A post's headings sit below the page's own title: its level 1 is a second-level heading. */
export type Block =
  | { kind: 'image', src: string, alt: string }
  | { kind: 'text', tag: 'p' | 'h2' | 'h3' | 'h4', runs: Run[], id: string | null, name?: string }
  | { kind: 'list', ordered: boolean, items: Run[][][] }
  | { kind: 'embed', provider: EmbedProvider, id: string }
  | { kind: 'card', card: SiteCardKind, id: number };

const HEADING_TAGS = ['h2', 'h3', 'h4'] as const;

function toBlock(block: RichTextBlock): Block {
  switch (block.type) {
    case 'image': return { kind: 'image', src: block.attrs.src, alt: block.attrs.alt ?? '' };
    case 'heading': return { kind: 'text', tag: HEADING_TAGS[block.attrs.level - 1] ?? 'h4', runs: (block.content ?? []).map(toRun), id: null };
    case 'bulletList':
    case 'orderedList':
      return { kind: 'list', ordered: block.type === 'orderedList', items: block.content.map(item => item.content.map(paragraph => (paragraph.content ?? []).map(toRun))) };
    case 'embed': return { kind: 'embed', provider: block.attrs.provider, id: block.attrs.id };
    case 'siteCard': return { kind: 'card', card: block.attrs.kind, id: block.attrs.id };
    default: return { kind: 'text', tag: 'p', runs: (block.content ?? []).map(toRun), id: null };
  }
}

function toRun(inline: RichTextInline): Run {
  const run: Run = { lineBreak: inline.type === 'hardBreak', text: '', bold: false, italic: false, href: null, fontSize: null, fontFamily: null };
  if (inline.type !== 'text')
    return run;
  run.text = inline.text;
  for (const mark of inline.marks ?? []) {
    if (mark.type === 'link')
      run.href = mark.attrs.href;
    else if (mark.type === 'textStyle') {
      run.fontSize = mark.attrs.fontSize ?? null;
      run.fontFamily = mark.attrs.fontFamily ?? null;
    } else
      run[mark.type] = true;
  }
  return run;
}

/** What a heading's text makes of itself as an address on the page: lowercase words joined by hyphens ('Rules of play' is 'rules-of-play'). */
export function headingSlug(text: string): string {
  return text.toLowerCase().normalize('NFKD').replace(/\p{M}+/gu, '').split(/[^\p{L}\p{N}]+/u).filter(word => word.length > 0).join('-');
}

/** What each heading's address starts with, so it can't be the address of anything else on the page (a form field, a section). */
export const ANCHOR_PREFIX = 'section-';

/** The blocks with each heading given an address of its own (the same text twice gets '-2', '-3'). */
function withAnchors(blocks: Block[]): Block[] {
  const used = new Set<string>();
  return blocks.map(block => {
    if (block.kind !== 'text' || block.tag === 'p')
      return block;
    const base = ANCHOR_PREFIX + (headingSlug(block.runs.map(run => run.text).join('')) || 'heading');
    let id = base;
    let n = 2;
    while (used.has(id))
      id = `${base}-${n++}`;
    used.add(id);
    return { ...block, id, name: block.runs.map(run => run.text).join('') };
  });
}

/** A post's rich text, drawn element by element from its document: never as HTML. */
@Component({
  selector: 'app-rich-text-content',
  imports: [NgTemplateOutlet, RouterLink, RichTextCardComponent, RichTextEmbedComponent],
  templateUrl: './richTextContent.component.html',
  styleUrl: './richTextContent.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.list-markers]': 'listMarkers()' },
})
export class RichTextContentComponent {
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly injector = inject(Injector);
  private readonly fragment = toSignal(this.route.fragment);

  /** The post's content, a JSON document. */
  readonly content = input.required<string>();

  /** Gives each heading an address and a link to it, so a part of the text can be linked to. */
  readonly anchors = input(false);

  /** Shows a list's bullets or numbers (the site's base styles take them off): for text that refers to its own items, as rules do. */
  readonly listMarkers = input(false);

  readonly blocks = computed<Block[]>(() => {
    const blocks = parseDocument(this.content()).content.map(toBlock);
    return this.anchors() ? withAnchors(blocks) : blocks;
  });

  constructor() {
    // A link to a heading from another page: the router scrolls once, when the navigation ends, and the text may not be drawn yet
    // Once for each address: the text changing later (staff save it, live) doesn't pull a reader back to the heading
    let scrolledTo: string | null = null;
    effect(() => {
      const fragment = this.fragment();
      if (this.anchors() && fragment && fragment !== scrolledTo && this.blocks().length > 0) {
        scrolledTo = fragment;
        untracked(() => afterNextRender(() => document.getElementById(fragment)?.scrollIntoView(), { injector: this.injector }));
      }
    });
  }

  /** A link to a page of this site opens in the app; a click that asks for a new tab or window stays the browser's. */
  open(event: MouseEvent, href: string): void {
    if (!href.startsWith('/') || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey)
      return;
    event.preventDefault();
    void this.router.navigateByUrl(href);
  }
}
