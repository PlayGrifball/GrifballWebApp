import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { EmbedProvider, parseDocument, RichTextBlock, RichTextInline, SiteCardKind } from '../richText';
import { BlogCardComponent } from '../blogCard/blogCard.component';
import { BlogEmbedComponent } from '../blogEmbed/blogEmbed.component';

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
  | { kind: 'text', tag: 'p' | 'h2' | 'h3' | 'h4', runs: Run[] }
  | { kind: 'list', ordered: boolean, items: Run[][][] }
  | { kind: 'embed', provider: EmbedProvider, id: string }
  | { kind: 'card', card: SiteCardKind, id: number };

const HEADING_TAGS = ['h2', 'h3', 'h4'] as const;

function toBlock(block: RichTextBlock): Block {
  switch (block.type) {
    case 'image': return { kind: 'image', src: block.attrs.src, alt: block.attrs.alt ?? '' };
    case 'heading': return { kind: 'text', tag: HEADING_TAGS[block.attrs.level - 1] ?? 'h4', runs: (block.content ?? []).map(toRun) };
    case 'bulletList':
    case 'orderedList':
      return { kind: 'list', ordered: block.type === 'orderedList', items: block.content.map(item => item.content.map(paragraph => (paragraph.content ?? []).map(toRun))) };
    case 'embed': return { kind: 'embed', provider: block.attrs.provider, id: block.attrs.id };
    case 'siteCard': return { kind: 'card', card: block.attrs.kind, id: block.attrs.id };
    default: return { kind: 'text', tag: 'p', runs: (block.content ?? []).map(toRun) };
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

/** A post's rich text, drawn element by element from its document: never as HTML. */
@Component({
  selector: 'app-blog-content',
  imports: [NgTemplateOutlet, BlogCardComponent, BlogEmbedComponent],
  templateUrl: './blogContent.component.html',
  styleUrl: './blogContent.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BlogContentComponent {
  private readonly router = inject(Router);

  /** The post's content, a JSON document. */
  readonly content = input.required<string>();

  readonly blocks = computed<Block[]>(() => parseDocument(this.content()).content.map(toBlock));

  /** A link to a page of this site opens in the app; a click that asks for a new tab or window stays the browser's. */
  open(event: MouseEvent, href: string): void {
    if (!href.startsWith('/') || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey)
      return;
    event.preventDefault();
    void this.router.navigateByUrl(href);
  }
}
