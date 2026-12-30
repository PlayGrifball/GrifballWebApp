import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { FONT_FAMILIES, FONT_SIZES, MAX_IMAGE_BYTES, RichTextDocument } from '../richText';
import { RichTextEditorComponent } from './richTextEditor.component';
import { chooseOption, optionLabels, selectedText } from '@shared/testing/matSelect';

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

  it('shows list markers only where asked for (the blog\'s editor looks as it did)', async () => {
    expect(element.classList.contains('list-markers')).toBeFalse();

    fixture.componentRef.setInput('listMarkers', true);
    await fixture.whenStable();

    expect(element.classList.contains('list-markers')).toBeTrue();
  });

  it('starts from the content', () => {
    expect(text().textContent).toBe('Hello');
  });

  it('bolds and italicizes the selection, and shows the buttons pressed', async () => {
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

  /** A toolbar list, by its label. */
  const picker = (label: string) => Array.from(element.querySelectorAll('.toolbar mat-form-field'))
    .find(f => f.querySelector('mat-label')!.textContent!.trim() === label)!.querySelector<HTMLElement>('mat-select')!;
  const frame = () => new Promise(resolve => requestAnimationFrame(() => resolve(undefined)));

  /** Picks from a toolbar list as a user does: the list takes the focus from the text, and the text gets it back. */
  async function pickFrom(label: string, option: string): Promise<void> {
    picker(label).focus();
    chooseOption(fixture, picker(label), option);
    await frame();
    await fixture.whenStable();
  }

  it('offers the block styles, sizes and fonts, each labeled, showing what the cursor is in', async () => {
    expect(optionLabels(fixture, picker('Style'))).toEqual(['Text', 'Heading 1', 'Heading 2', 'Heading 3']);
    expect(optionLabels(fixture, picker('Size'))).toEqual(['Normal', ...FONT_SIZES.map(o => o.label)]);
    expect(optionLabels(fixture, picker('Font'))).toEqual(['Site font', ...FONT_FAMILIES.map(o => o.label)]);
    expect([await selectedText(fixture, picker('Style')), await selectedText(fixture, picker('Size')), await selectedText(fixture, picker('Font'))])
      .toEqual(['Text', 'Normal', 'Site font']);
  });

  it('applies a size and a font picked from the lists to the text that was selected, and gives it the focus back', async () => {
    // "He" of "Hello"
    component['editor']!.commands.setTextSelection({ from: 1, to: 3 });

    await pickFrom('Size', 'Huge');
    await pickFrom('Font', 'Georgia');

    const sized = text().querySelector<HTMLElement>('span[style]')!;
    expect(sized.textContent).toBe('He');
    expect(sized.style.fontSize).toBe('3rem');
    expect(sized.style.fontFamily).toContain('Georgia');
    expect(document.activeElement).toBe(text());
    expect(await selectedText(fixture, picker('Size'))).toBe('Huge');

    await pickFrom('Size', 'Normal');
    await pickFrom('Font', 'Site font');
    expect(markTypes()).toEqual([]);
  });

  it('turns the block into the style picked from the list', async () => {
    selectAll();

    await pickFrom('Style', 'Heading 2');
    expect(text().querySelector('h2')!.textContent).toBe('Hello');
    expect(await selectedText(fixture, picker('Style'))).toBe('Heading 2');

    await pickFrom('Style', 'Text');
    expect(text().querySelector('h2')).toBeNull();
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

  function paste(fill: (transfer: DataTransfer) => void): void {
    const transfer = new DataTransfer();
    fill(transfer);
    text().dispatchEvent(new ClipboardEvent('paste', { clipboardData: transfer, bubbles: true, cancelable: true }));
  }

  it('pastes the text, not a picture of it, when the clipboard holds both', () => {
    paste(transfer => {
      transfer.setData('text/plain', 'From a document');
      transfer.setData('text/html', '<p>From a document</p>');
      transfer.items.add(image());
    });

    expect(upload).not.toHaveBeenCalled();
    expect(text().textContent).toContain('From a document');
  });

  it('leaves an image dragged within the post to be moved, not uploaded again', () => {
    const transfer = new DataTransfer();
    transfer.items.add(image());
    const view = component['editor']!.view;
    const drop = new DragEvent('drop', { dataTransfer: transfer, cancelable: true });

    view.someProp('handleDrop', handle => handle(view, drop, view.state.doc.slice(0, 0), true));

    expect(upload).not.toHaveBeenCalled();
  });

  it('puts an image where it was added, replacing nothing selected since', () => {
    const answer = new Subject<string>();
    upload.and.returnValue(answer);
    pick(image());
    selectAll();

    answer.next('/api/blog/images/6');
    answer.complete();

    expect(text().textContent).toContain('Hello');
    expect(text().querySelector('img')).not.toBeNull();
  });

  it('adds several images in the order picked', () => {
    const answers = [new Subject<string>(), new Subject<string>()];
    upload.and.returnValues(...answers);
    const transfer = new DataTransfer();
    transfer.items.add(image());
    transfer.items.add(new File([new Uint8Array(8)], 'b', { type: 'image/png' }));
    const input = element.querySelector<HTMLInputElement>('input[type="file"]')!;
    input.files = transfer.files;
    input.dispatchEvent(new Event('change'));
    // One at a time: the second waits for the first
    expect(upload).toHaveBeenCalledTimes(1);

    answers[0].next('/api/blog/images/1');
    answers[0].complete();
    answers[1].next('/api/blog/images/2');
    answers[1].complete();

    expect(Array.from(text().querySelectorAll('img[src^="/api"]'), i => i.getAttribute('src')))
      .toEqual(['/api/blog/images/1', '/api/blog/images/2']);
  });

  it('keeps only the sizes and fonts it offers from pasted text', () => {
    selectAll();

    paste(transfer => transfer.setData('text/html',
      '<p><span style="font-size: 11pt; font-family: Calibri">Odd</span><span style="font-size: 2rem; font-family: \'Times New Roman\', Times, serif">Listed</span></p>'));

    const json = changes.at(-1)!;
    expect(json).not.toContain('11pt');
    expect(json).not.toContain('Calibri');
    expect(json).toContain('"fontSize":"2rem"');
    expect(json).toContain(JSON.stringify("'Times New Roman', Times, serif"));
  });

  it("describes the selected image, and shows its description", async () => {
    pick(image());
    const view = component['editor']!.view;
    let at = -1;
    view.state.doc.descendants((node, pos) => { if (node.type.name === 'image') at = pos; });
    component['editor']!.commands.setNodeSelection(at);
    await fixture.whenStable();
    expect(element.querySelector<HTMLInputElement>('input[maxlength="2000"]')).not.toBeNull();

    component.describeImage('A hammer');

    expect(changes.at(-1)).toContain('"alt":"A hammer"');
  });

  it('opens the link address field, and keeps it open while the address is refused', async () => {
    selectAll();
    button('Link').click();
    await fixture.whenStable();
    const field = element.querySelector<HTMLInputElement>('input[placeholder^="https"]')!;

    field.value = 'nope';
    field.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await fixture.whenStable();

    expect(element.querySelector('.status')!.textContent).toContain('A link starts with');
    expect(component.linking()).toBeTrue();
    field.value = '/seasons';
    field.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await fixture.whenStable();
    expect(component.linking()).toBeFalse();
    expect(markTypes()).toEqual(['link']);
  });

  it('uploads images dropped from outside the post', () => {
    const transfer = new DataTransfer();
    transfer.items.add(image());
    const view = component['editor']!.view;
    const drop = new DragEvent('drop', { dataTransfer: transfer, cancelable: true });

    view.someProp('handleDrop', handle => handle(view, drop, view.state.doc.slice(0, 0), false));

    expect(upload).toHaveBeenCalledTimes(1);
  });

  it("turns the cursor's block into a heading and back, and shows which it is", async () => {
    component.block('h2');
    await fixture.whenStable();

    expect(JSON.stringify(latest())).toContain('"type":"heading","attrs":{"level":2}');
    expect(component.selection().block).toBe('h2');

    component.block('paragraph');
    expect(latest().content[0].type).toBe('paragraph');
    expect(component.selection().block).toBe('paragraph');
  });

  it('makes bulleted and numbered lists, and shows them pressed', async () => {
    button('Bulleted list').click();
    await fixture.whenStable();
    expect(latest().content[0].type).toBe('bulletList');
    expect(button('Bulleted list').getAttribute('aria-pressed')).toBe('true');

    button('Bulleted list').click();
    button('Numbered list').click();
    await fixture.whenStable();
    expect(latest().content[0].type).toBe('orderedList');
    expect(button('Numbered list').getAttribute('aria-pressed')).toBe('true');
  });

  it('adds a video from its address, and a card from a page of the site', async () => {
    button('Add a video').click();
    await fixture.whenStable();
    const field = () => element.querySelector<HTMLInputElement>('input[placeholder^="https://youtu"]')!;
    field().value = 'https://youtu.be/dQw4w9WgXcQ';
    field().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await fixture.whenStable();

    expect(JSON.stringify(latest())).toContain('{"type":"embed","attrs":{"provider":"youtube","id":"dQw4w9WgXcQ"}}');
    expect(text().querySelector('[data-embed="youtube"]')!.textContent).toContain('YouTube video: dQw4w9WgXcQ');
    expect(component.adding()).toBeNull();

    button('Add a card of a page').click();
    await fixture.whenStable();
    const card = element.querySelector<HTMLInputElement>('input[placeholder^="/season"]')!;
    card.value = 'https://grifball.xyz/season/12/team/5';
    element.querySelector<HTMLButtonElement>('.row button')!.click();
    await fixture.whenStable();

    expect(JSON.stringify(latest())).toContain('{"type":"siteCard","attrs":{"kind":"team","id":5}}');
    expect(text().querySelector('[data-card="team"]')!.textContent).toContain('Team card: #5');
  });

  it('says what a video or a card accepts when the address is neither', async () => {
    button('Add a video').click();
    await fixture.whenStable();
    element.querySelector<HTMLInputElement>('.row input')!.value = 'https://vimeo.com/1';
    element.querySelector<HTMLButtonElement>('.row button')!.click();
    await fixture.whenStable();
    expect(element.querySelector('.status')!.textContent).toContain('YouTube');

    button('Add a card of a page').click();
    await fixture.whenStable();
    element.querySelector<HTMLInputElement>('.row input')!.value = '/chat';
    element.querySelector<HTMLButtonElement>('.row button')!.click();
    await fixture.whenStable();

    expect(element.querySelector('.status')!.textContent).toContain('season, a team, a player or a match');
    expect(changes).toEqual([]);
  });

  it('puts the video field away again from its button', async () => {
    button('Add a video').click();
    await fixture.whenStable();
    expect(component.adding()).toBe('video');

    button('Add a video').click();
    await fixture.whenStable();

    expect(component.adding()).toBeNull();
  });

  it('keeps a pasted video and card, and leaves out one that is neither', () => {
    paste(transfer => transfer.setData('text/html',
      '<div data-embed="youtube" data-id="dQw4w9WgXcQ"></div><div data-embed="vimeo" data-id="1"></div><div data-embed="youtube" data-id="short"></div>'
      + '<div data-card="season" data-id="12"></div><div data-card="other" data-id="1"></div><div data-card="team" data-id="0"></div>'));

    const json = changes.at(-1)!;
    expect(json).toContain('{"type":"embed","attrs":{"provider":"youtube","id":"dQw4w9WgXcQ"}}');
    expect(json).toContain('{"type":"siteCard","attrs":{"kind":"season","id":12}}');
    expect(json).not.toContain('vimeo');
    expect(json).not.toContain('"short"');
    expect(json).not.toContain('"kind":"other"');
    expect(json).not.toContain('"id":0');
  });
});
