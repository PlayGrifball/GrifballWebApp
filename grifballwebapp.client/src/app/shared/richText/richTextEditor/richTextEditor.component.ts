import { afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { Editor } from '@tiptap/core';
import type { Transaction } from '@tiptap/pm/state';
import { catchError, concatMap, filter, finalize, from, Observable, of, take, tap, toArray } from 'rxjs';
import { FONT_FAMILIES, FONT_SIZES, HEADING_LEVELS, IMAGE_TYPES, isLinkable, MAX_IMAGE_BYTES, parseDocument, parseSiteUrl, parseVideoUrl } from '../richText';
import { richTextExtensions } from './extensions';

/** What is set where the cursor is: the toolbar's pressed buttons and picked options. */
export interface Selection {
  bold: boolean;
  italic: boolean;
  fontSize: string;
  fontFamily: string;
  link: string;
  /** What the block with the cursor is: 'paragraph', or 'h1' to 'h3'. */
  block: string;
  bulletList: boolean;
  orderedList: boolean;
  /** The selected image's description; null when no image is selected. */
  imageAlt: string | null;
  canUndo: boolean;
  canRedo: boolean;
}

const NOTHING: Selection = { bold: false, italic: false, fontSize: '', fontFamily: '', link: '', block: 'paragraph', bulletList: false, orderedList: false, imageAlt: null, canUndo: false, canRedo: false };

/**
 * A "what you see is what you get" editor (TipTap) for a post: text, bold, italics, links, sizes, fonts and images, the
 * images uploaded as they're added (picked, pasted or dropped). It starts from `content` and says each change.
 * The editor itself is made in the browser alone.
 */
@Component({
  selector: 'app-rich-text-editor',
  imports: [MatButtonModule, MatFormFieldModule, MatIconModule, MatSelectModule],
  templateUrl: './richTextEditor.component.html',
  styleUrl: './richTextEditor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.list-markers]': 'listMarkers()' },
})
export class RichTextEditorComponent {
  /** The document to start from, as JSON; empty for a new one. Read once, when the editor is made. */
  readonly content = input('');
  /** Uploads an image and answers where it is read from. */
  readonly upload = input.required<(image: File) => Observable<string>>();
  /** What the text box is called to a screen reader. */
  readonly label = input('Post text');
  /** Shows a list's bullets or numbers while writing (as the page that shows the text does). */
  readonly listMarkers = input(false);
  /** The document as JSON, after each change. */
  readonly contentChange = output<string>();

  readonly sizes = FONT_SIZES;
  readonly fonts = FONT_FAMILIES;
  readonly imageTypes = IMAGE_TYPES.join(',');
  readonly headings = HEADING_LEVELS;

  readonly selection = signal(NOTHING);
  readonly uploading = signal(0);
  /** Why the last image or link was refused. */
  readonly problem = signal('');
  /** The link's address field is open. */
  readonly linking = signal(false);
  /** The field for a video's or a page's address is open, for which. */
  readonly adding = signal<'video' | 'card' | null>(null);

  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private editor: Editor | null = null;
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    afterNextRender(() => this.create());
    this.destroyRef.onDestroy(() => {
      this.editor?.destroy();
      this.editor = null;
    });
  }

  private create(): void {
    const content = this.content();
    const editor = new Editor({
      element: this.host().nativeElement,
      extensions: richTextExtensions(),
      content: content ? parseDocument(content) : '',
      // The editor's styles are the component's: none added to the page
      injectCSS: false,
      editorProps: {
        attributes: { role: 'textbox', 'aria-multiline': 'true', 'aria-label': this.label() },
        // A document's selection comes with a picture of itself: its text is what is pasted
        handlePaste: (_view, event) => !event.clipboardData?.getData('text/plain') && this.takeFiles(event.clipboardData?.files),
        // What is dragged within the text is moved by the editor, though a browser offers a dragged image as a file too
        handleDrop: (view, event, _slice, moved) => !moved && !view.dragging
          && this.takeFiles(event.dataTransfer?.files, view.posAtCoords({ left: event.clientX, top: event.clientY })?.pos),
      },
      onUpdate: ({ editor }) => this.contentChange.emit(JSON.stringify(editor.getJSON())),
      onTransaction: ({ editor: changed }) => this.readSelection(changed),
    });
    this.editor = editor;
    this.readSelection(editor);
  }

  private readSelection(editor: Editor): void {
    const style = editor.getAttributes('textStyle');
    this.selection.set({
      bold: editor.isActive('bold'),
      italic: editor.isActive('italic'),
      fontSize: (style['fontSize'] as string | undefined) ?? '',
      fontFamily: (style['fontFamily'] as string | undefined) ?? '',
      link: (editor.getAttributes('link')['href'] as string | undefined) ?? '',
      block: editor.isActive('heading') ? `h${editor.getAttributes('heading')['level'] as number}` : 'paragraph',
      bulletList: editor.isActive('bulletList'),
      orderedList: editor.isActive('orderedList'),
      imageAlt: editor.isActive('image') ? (editor.getAttributes('image')['alt'] as string) : null,
      canUndo: editor.can().undo(),
      canRedo: editor.can().redo(),
    });
  }

  bold(): void {
    this.editor?.chain().focus().toggleBold().run();
  }

  italic(): void {
    this.editor?.chain().focus().toggleItalic().run();
  }

  /** The cursor's block as a paragraph, or a heading of `level` ('h1' to 'h3'). */
  block(value: string): void {
    const chain = this.editor?.chain().focus();
    (value === 'paragraph' ? chain?.setParagraph() : chain?.setHeading({ level: Number(value.slice(1)) as 1 | 2 | 3 }))?.run();
  }

  bulletList(): void {
    this.editor?.chain().focus().toggleBulletList().run();
  }

  orderedList(): void {
    this.editor?.chain().focus().toggleOrderedList().run();
  }

  /** Puts a video (a YouTube or Twitch address) or a card (an address of one of the site's pages) in the text after the
   * block with the cursor; says what is accepted when the address is neither. */
  addBlock(address: string): void {
    const editor = this.editor!;
    const video = this.adding() === 'video';
    const found = video ? parseVideoUrl(address) : parseSiteUrl(address);
    if (!found) {
      this.problem.set(video
        ? 'Paste the address of a YouTube video, or of a Twitch video or channel.'
        : 'Paste the address of a season, a team, a player or a match of this site (like /season/12).');
      return;
    }
    this.problem.set('');
    this.adding.set(null);
    editor.chain().focus().insertContent({ type: video ? 'embed' : 'siteCard', attrs: found }).run();
  }

  undo(): void {
    this.editor?.chain().focus().undo().run();
  }

  redo(): void {
    this.editor?.chain().focus().redo().run();
  }

  /** The size of the selected text, or of what is typed next; empty for the usual size. */
  size(value: string): void {
    const chain = this.editor?.chain().focus();
    (value ? chain?.setFontSize(value) : chain?.unsetFontSize())?.run();
  }

  /** The font of the selected text, or of what is typed next; empty for the site's. */
  font(value: string): void {
    const chain = this.editor?.chain().focus();
    (value ? chain?.setFontFamily(value) : chain?.unsetFontFamily())?.run();
  }

  /** Links the selected text to `address`, or the whole link the cursor is in; an empty address removes the link. With
   * nothing selected and no link there, the address itself is added as a link. */
  link(address: string): void {
    // Only the toolbar calls it, which is there once the editor is
    const editor = this.editor!;
    const href = address.trim();
    if (href && !isLinkable(href)) {
      this.problem.set('A link starts with https://, http:// or / (a page of this site).');
      return;
    }
    this.problem.set('');
    this.linking.set(false);
    const chain = editor.chain().focus().extendMarkRange('link');
    if (!href)
      chain.unsetLink().run();
    else if (editor.state.selection.empty && !editor.isActive('link'))
      chain.insertContent({ type: 'text', text: href, marks: [{ type: 'link', attrs: { href } }] }).run();
    else
      chain.setLink({ href }).run();
  }

  /** The selected image's description, read by screen readers and shown if the image can't be. */
  describeImage(alt: string): void {
    this.editor?.chain().updateAttributes('image', { alt }).run();
  }

  pick(input: HTMLInputElement): void {
    this.takeFiles(input.files);
    // The same file picked again is a change again
    input.value = '';
  }

  /** Uploads and inserts the images among `files`, at `at` or where the cursor is; false when there is no file, so the
   * paste or drop goes on as usual. */
  private takeFiles(files: FileList | null | undefined, at?: number): boolean {
    if (!files?.length)
      return false;
    this.problem.set('');
    const images = Array.from(files).filter(file => this.accepts(file));
    if (images.length)
      this.add(images, at);
    return true;
  }

  private accepts(file: File): boolean {
    if (!IMAGE_TYPES.includes(file.type))
      this.problem.set('Only PNG, JPEG, GIF and WebP images can be used.');
    else if (file.size > MAX_IMAGE_BYTES)
      this.problem.set('An image is 5 MB at most.');
    else
      return true;
    return false;
  }

  /** Uploads the images one after another, then puts them in together where they were added, wherever that has moved to
   * meanwhile: what is selected by then stays. */
  private add(images: File[], at: number | undefined): void {
    const editor = this.editor!;
    let position = at ?? editor.state.selection.to;
    const follow = ({ transaction }: { transaction: Transaction }) => position = transaction.mapping.map(position);
    editor.on('transaction', follow);
    this.uploading.update(n => n + images.length);
    from(images).pipe(
      concatMap(image => this.upload()(image).pipe(
        take(1),
        catchError(() => {
          this.problem.set('The image failed to upload.');
          return of(null);
        }),
        tap(() => this.uploading.update(n => n - 1)),
      )),
      filter(src => src !== null),
      toArray(),
      takeUntilDestroyed(this.destroyRef),
      finalize(() => editor.off('transaction', follow)),
    ).subscribe(sources => {
      if (sources.length)
        editor.commands.insertContentAt(position, sources.map(src => ({ type: 'image', attrs: { src, alt: '' } })), { updateSelection: false });
    });
  }
}
