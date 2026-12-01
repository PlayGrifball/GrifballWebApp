import { afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { Editor } from '@tiptap/core';
import { Observable } from 'rxjs';
import { FONT_FAMILIES, FONT_SIZES, IMAGE_TYPES, isLinkable, MAX_IMAGE_BYTES, parseDocument } from '../richText';
import { richTextExtensions } from './extensions';

/** What is set where the cursor is: the toolbar's pressed buttons and picked options. */
export interface Selection {
  bold: boolean;
  italic: boolean;
  fontSize: string;
  fontFamily: string;
  link: string;
  /** The selected image's description; null when no image is selected. */
  imageAlt: string | null;
  canUndo: boolean;
  canRedo: boolean;
}

const NOTHING: Selection = { bold: false, italic: false, fontSize: '', fontFamily: '', link: '', imageAlt: null, canUndo: false, canRedo: false };

/**
 * A "what you see is what you get" editor (TipTap) for a post: text, bold, italics, links, sizes, fonts and images, the
 * images uploaded as they're added (picked, pasted or dropped). It starts from `content` and says each change.
 * The editor itself is made in the browser alone.
 */
@Component({
  selector: 'app-rich-text-editor',
  imports: [MatButtonModule, MatIconModule],
  templateUrl: './richTextEditor.component.html',
  styleUrl: './richTextEditor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RichTextEditorComponent {
  /** The document to start from, as JSON; empty for a new one. Read once, when the editor is made. */
  readonly content = input('');
  /** Uploads an image and answers where it is read from. */
  readonly upload = input.required<(image: File) => Observable<string>>();
  /** The document as JSON, after each change. */
  readonly contentChange = output<string>();

  readonly sizes = FONT_SIZES;
  readonly fonts = FONT_FAMILIES;
  readonly imageTypes = IMAGE_TYPES.join(',');

  readonly selection = signal(NOTHING);
  readonly uploading = signal(0);
  /** Why the last image or link was refused. */
  readonly problem = signal('');
  /** The link's address field is open. */
  readonly linking = signal(false);

  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private editor: Editor | null = null;

  constructor() {
    afterNextRender(() => this.create());
    inject(DestroyRef).onDestroy(() => {
      this.editor?.destroy();
      this.editor = null;
    });
  }

  private create(): void {
    const content = this.content();
    this.editor = new Editor({
      element: this.host().nativeElement,
      extensions: richTextExtensions(),
      content: content ? parseDocument(content) : '',
      // The editor's styles are the component's: none added to the page
      injectCSS: false,
      editorProps: {
        attributes: { role: 'textbox', 'aria-multiline': 'true', 'aria-label': 'Post text' },
        handlePaste: (_view, event) => this.takeFiles(event.clipboardData?.files),
        handleDrop: (_view, event) => this.takeFiles(event.dataTransfer?.files),
      },
      onUpdate: ({ editor }) => this.contentChange.emit(JSON.stringify(editor.getJSON())),
      onTransaction: () => this.readSelection(),
    });
    this.readSelection();
  }

  private readSelection(): void {
    const editor = this.editor;
    if (!editor)
      return;
    const style = editor.getAttributes('textStyle');
    this.selection.set({
      bold: editor.isActive('bold'),
      italic: editor.isActive('italic'),
      fontSize: (style['fontSize'] as string | undefined) ?? '',
      fontFamily: (style['fontFamily'] as string | undefined) ?? '',
      link: (editor.getAttributes('link')['href'] as string | undefined) ?? '',
      imageAlt: editor.isActive('image') ? (editor.getAttributes('image')['alt'] as string | null) ?? '' : null,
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
    const editor = this.editor;
    if (!editor)
      return;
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

  /** Uploads and inserts the images among `files`; false when there is no file, so the paste or drop goes on as usual. */
  private takeFiles(files: FileList | null | undefined): boolean {
    if (!files?.length)
      return false;
    this.problem.set('');
    for (const file of Array.from(files))
      this.add(file);
    return true;
  }

  private add(file: File): void {
    if (!IMAGE_TYPES.includes(file.type)) {
      this.problem.set('Only PNG, JPEG, GIF and WebP images can be used.');
      return;
    }
    if (file.size > MAX_IMAGE_BYTES) {
      this.problem.set('An image is 5 MB at most.');
      return;
    }
    this.uploading.update(n => n + 1);
    this.upload()(file).subscribe({
      next: src => {
        this.uploading.update(n => n - 1);
        // A paragraph after it, to go on writing in
        this.editor?.chain().focus().insertContent([{ type: 'image', attrs: { src, alt: '' } }, { type: 'paragraph' }]).run();
      },
      error: () => {
        this.uploading.update(n => n - 1);
        this.problem.set('The image failed to upload.');
      },
    });
  }
}
