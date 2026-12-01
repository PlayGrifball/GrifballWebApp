import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { parseDocument, RichTextInline } from '../richText';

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

export type Block =
  | { image: true, src: string, alt: string }
  | { image: false, runs: Run[] };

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
  imports: [NgTemplateOutlet],
  templateUrl: './blogContent.component.html',
  styleUrl: './blogContent.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BlogContentComponent {
  private readonly router = inject(Router);

  /** The post's content, a JSON document. */
  readonly content = input.required<string>();

  readonly blocks = computed<Block[]>(() => parseDocument(this.content()).content.map(block => block.type === 'image'
    ? { image: true, src: block.attrs.src, alt: block.attrs.alt ?? '' }
    : { image: false, runs: (block.content ?? []).map(toRun) }));

  /** A link to a page of this site opens in the app; a click that asks for a new tab or window stays the browser's. */
  open(event: MouseEvent, href: string): void {
    if (!href.startsWith('/') || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey)
      return;
    event.preventDefault();
    void this.router.navigateByUrl(href);
  }
}
