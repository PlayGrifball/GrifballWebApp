import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { MAX_IMAGE_BYTES, RichTextDocument } from '../richText';
import { RichTextEditorComponent } from './richTextEditor.component';

const hello = '{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hello"}]}]}';

describe('RichTextEditorComponent', () => {
  let fixture: ComponentFixture<RichTextEditorComponent>;
  let component: RichTextEditorComponent;
  let element: HTMLElement;
  let changes: string[];
  let upload: jasmine.Spy<(image: File) => Observable<string>>;

  beforeEach(async () => {
    upload = jasmine.createSpy('upload').and.returnValue(of('/api/blog/images/5'));
    fixture = TestBed.createComponent(RichTextEditorComponent);
    fixture.componentRef.setInput('content', hello);
    fixture.componentRef.setInput('upload', upload);
    component = fixture.componentInstance;
    changes = [];
    component.contentChange.subscribe(content => changes.push(content));
    await fixture.whenStable();
    element = fixture.nativeElement as HTMLElement;
  });

  const text = () => element.querySelector<HTMLElement>('.ProseMirror')!;
  const latest = () => JSON.parse(changes.at(-1)!) as RichTextDocument;
  const button = (label: string) => element.querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;

  /** Selects all the text, as Ctrl+A does. */
  function selectAll(): void {
    text().focus();
    text().dispatchEvent(new KeyboardEvent('keydown', { key: 'a', code: 'KeyA', keyCode: 65, ctrlKey: !navigator.platform.includes('Mac'), metaKey: navigator.platform.includes('Mac'), bubbles: true }));
  }

  function image(type = 'image/png', size = 8): File {
    return new File([new Uint8Array(size)], 'a', { type });
  }

  function pick(file: File): void {
    const transfer = new DataTransfer();
    transfer.items.add(file);
    const input = element.querySelector<HTMLInputElement>('input[type="file"]')!;
    input.files = transfer.files;
    input.dispatchEvent(new Event('change'));
  }

  function markTypes(): string[] {
    const paragraph = latest().content[0];
    return paragraph.type === 'paragraph' && paragraph.content?.[0].type === 'text'
      ? (paragraph.content[0].marks ?? []).map(mark => mark.type)
      : [];
  }

  it('starts from the content', () => {
    expect(text().textContent).toBe('Hello');
  });

  it('bolds and italicises the selection, and shows the buttons pressed', async () => {
    selectAll();

    button('Bold').click();
    button('Italic').click();
    await fixture.whenStable();

    expect(markTypes()).toEqual(jasmine.arrayWithExactContents(['bold', 'italic']));
    expect(button('Bold').getAttribute('aria-pressed')).toBe('true');
    expect(text().querySelector('strong')).not.toBeNull();
  });

  it('sets and unsets the size and font', () => {
    selectAll();

    component.size('2rem');
    component.font('Georgia, serif');

    expect(JSON.stringify(latest())).toContain('"fontSize":"2rem"');
    expect(JSON.stringify(latest())).toContain('"fontFamily":"Georgia, serif"');

    component.size('');
    component.font('');

    expect(markTypes()).toEqual([]);
  });

  it('links the selection, removes the link, and refuses another kind of address', async () => {
    selectAll();

    component.link('javascript:alert(1)');
    await fixture.whenStable();
    expect(element.querySelector('.status')!.textContent).toContain('A link starts with');
    expect(changes).toEqual([]);

    component.link(' /seasons ');
    expect(markTypes()).toEqual(['link']);

    component.link('');
    expect(markTypes()).toEqual([]);
  });

  it('adds the address as a link when nothing is selected', () => {
    component.link('https://example.com');

    expect(JSON.stringify(latest())).toContain('"text":"https://example.com"');
  });

  it('undoes and redoes', () => {
    selectAll();
    component.bold();

    component.undo();
    expect(markTypes()).toEqual([]);

    component.redo();
    expect(markTypes()).toEqual(['bold']);
  });

  it('uploads a picked image and puts it in the text', () => {
    pick(image());

    expect(upload).toHaveBeenCalledTimes(1);
    expect(JSON.stringify(latest())).toContain('"src":"/api/blog/images/5"');
  });

  it('says an upload is on its way', async () => {
    const answer = new Subject<string>();
    upload.and.returnValue(answer);

    pick(image());
    await fixture.whenStable();

    expect(element.querySelector('.status')!.textContent).toContain('Uploading');
    answer.next('/api/blog/images/6');
    await fixture.whenStable();
    expect(element.querySelector('.status')!.textContent).not.toContain('Uploading');
  });

  it('refuses another kind of file and a too large one, without uploading', async () => {
    pick(image('image/svg+xml'));
    await fixture.whenStable();
    expect(element.querySelector('.status')!.textContent).toContain('Only PNG');

    pick(image('image/png', MAX_IMAGE_BYTES + 1));
    await fixture.whenStable();
    expect(element.querySelector('.status')!.textContent).toContain('5 MB');
    expect(upload).not.toHaveBeenCalled();
  });

  it('says when an upload failed', async () => {
    upload.and.returnValue(throwError(() => new Error('no')));

    pick(image());
    await fixture.whenStable();

    expect(element.querySelector('.status')!.textContent).toContain('failed to upload');
  });

  it('leaves out an image pasted from another page', () => {
    const transfer = new DataTransfer();
    transfer.setData('text/html', '<p>Hi<img src="https://example.com/a.png"></p>');

    text().dispatchEvent(new ClipboardEvent('paste', { clipboardData: transfer, bubbles: true, cancelable: true }));

    expect(text().querySelector('img[src^="https"]')).toBeNull();
  });

  it('takes a pasted image file as an upload', () => {
    const transfer = new DataTransfer();
    transfer.items.add(image());

    text().dispatchEvent(new ClipboardEvent('paste', { clipboardData: transfer, bubbles: true, cancelable: true }));

    expect(upload).toHaveBeenCalledTimes(1);
  });
});
