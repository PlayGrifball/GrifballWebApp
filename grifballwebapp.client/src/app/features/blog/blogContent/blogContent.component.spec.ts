import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RichTextDocument } from '../richText';
import { BlogContentComponent } from './blogContent.component';

const document_: RichTextDocument = {
  type: 'doc',
  content: [
    {
      type: 'paragraph',
      content: [
        { type: 'text', text: 'Ham', marks: [{ type: 'bold' }, { type: 'italic' }] },
        { type: 'text', text: 'mer', marks: [{ type: 'textStyle', attrs: { fontSize: '2rem', fontFamily: 'Georgia, serif' } }] },
        { type: 'hardBreak' },
        { type: 'text', text: 'Seasons', marks: [{ type: 'link', attrs: { href: '/seasons' } }] },
        { type: 'text', text: '<img src=x onerror=alert(1)>' },
      ],
    },
    { type: 'paragraph' },
    { type: 'image', attrs: { src: '/api/blog/images/3', alt: 'A hammer' } },
  ],
};

describe('BlogContentComponent', () => {
  let fixture: ComponentFixture<BlogContentComponent>;
  let element: HTMLElement;

  async function show(content: string): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    fixture = TestBed.createComponent(BlogContentComponent);
    fixture.componentRef.setInput('content', content);
    await fixture.whenStable();
    element = fixture.nativeElement as HTMLElement;
  }

  it('draws the text with its marks, no space added between runs', async () => {
    await show(JSON.stringify(document_));

    const spans = element.querySelectorAll('span');
    expect(element.querySelector('p')!.textContent).toContain('Hammer');
    expect(spans[0].classList).toContain('bold');
    expect(spans[0].classList).toContain('italic');
    expect(spans[1].style.fontSize).toBe('2rem');
    expect(spans[1].style.fontFamily).toContain('Georgia');
    expect(element.querySelectorAll('p')).toHaveSize(2);
  });

  it('shows markup in the text as text, and the image with its description', async () => {
    await show(JSON.stringify(document_));

    expect(element.textContent).toContain('<img src=x onerror=alert(1)>');
    expect(element.querySelectorAll('img')).toHaveSize(1);
    expect(element.querySelector('img')!.getAttribute('src')).toBe('/api/blog/images/3');
    expect(element.querySelector('img')!.alt).toBe('A hammer');
  });

  it("opens a link to one of the site's pages in the app", async () => {
    await show(JSON.stringify(document_));
    const navigate = spyOn(TestBed.inject(Router), 'navigateByUrl').and.resolveTo(true);
    const link = element.querySelector('a')!;
    const click = new MouseEvent('click', { button: 0, cancelable: true });

    link.dispatchEvent(click);

    expect(click.defaultPrevented).toBeTrue();
    expect(navigate).toHaveBeenCalledOnceWith('/seasons');
  });

  it('leaves other clicks to the browser', async () => {
    await show(JSON.stringify(document_));
    const navigate = spyOn(TestBed.inject(Router), 'navigateByUrl');
    const component = fixture.componentInstance;
    const newTab = new MouseEvent('click', { button: 0, ctrlKey: true, cancelable: true });
    const elsewhere = new MouseEvent('click', { button: 0, cancelable: true });

    component.open(newTab, '/seasons');
    component.open(elsewhere, 'https://example.com');

    expect(newTab.defaultPrevented).toBeFalse();
    expect(elsewhere.defaultPrevented).toBeFalse();
    expect(navigate).not.toHaveBeenCalled();
  });

  for (const content of ['not json', '{"type":"other"}', 'null'])
    it(`shows nothing for content it can't read (${content})`, async () => {
      await show(content);

      expect(element.textContent!.trim()).toBe('');
    });

  it('draws a size or a font alone, and an image with no description', async () => {
    await show(JSON.stringify({ type: 'doc', content: [
      { type: 'paragraph', content: [
        { type: 'text', text: 'a', marks: [{ type: 'textStyle', attrs: { fontSize: '2rem' } }] },
        { type: 'text', text: 'b', marks: [{ type: 'textStyle', attrs: { fontFamily: 'Georgia, serif' } }] },
      ] },
      { type: 'image', attrs: { src: '/api/blog/images/x' } },
    ] }));

    const spans = element.querySelectorAll('span');
    expect(spans[0].style.fontFamily).toBe('');
    expect(spans[1].style.fontSize).toBe('');
    expect(element.querySelector('img')!.alt).toBe('');
  });

  it('draws headings below the page title, and lists with their items', async () => {
    const paragraph = (text: string) => ({ type: 'paragraph', content: [{ type: 'text', text }] });
    await show(JSON.stringify({ type: 'doc', content: [
      { type: 'heading', attrs: { level: 1 }, content: [{ type: 'text', text: 'One' }] },
      { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'Two' }] },
      { type: 'heading', attrs: { level: 3 }, content: [{ type: 'text', text: 'Three' }] },
      { type: 'bulletList', content: [{ type: 'listItem', content: [paragraph('a')] }, { type: 'listItem', content: [paragraph('b')] }] },
      { type: 'orderedList', content: [{ type: 'listItem', content: [paragraph('c')] }] },
    ] }));

    expect(Array.from(element.querySelectorAll('h2, h3, h4'), h => h.tagName + h.textContent)).toEqual(['H2One', 'H3Two', 'H4Three']);
    expect(Array.from(element.querySelectorAll('ul li'), li => li.textContent)).toEqual(['a', 'b']);
    expect(element.querySelectorAll('ol li')).toHaveSize(1);
  });

  it('draws a video and a card for their components', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    fixture = TestBed.createComponent(BlogContentComponent);
    fixture.componentRef.setInput('content', JSON.stringify({ type: 'doc', content: [
      { type: 'embed', attrs: { provider: 'youtube', id: 'dQw4w9WgXcQ' } },
      { type: 'siteCard', attrs: { kind: 'season', id: 12 } },
    ] }));
    (fixture.nativeElement as HTMLElement).style.display = 'none';

    fixture.detectChanges();

    // The card asks for its season's name: it is named by its number until that comes
    TestBed.inject(HttpTestingController).expectOne('/api/seasons/12/name').flush('Autumn Brawl');
    expect(fixture.nativeElement.querySelector('app-blog-embed')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('app-blog-card')).not.toBeNull();
  });

  it('draws a heading deeper than the offered ones as the deepest, and a list item with no text', async () => {
    await show(JSON.stringify({ type: 'doc', content: [
      { type: 'heading', attrs: { level: 9 } },
      { type: 'bulletList', content: [{ type: 'listItem', content: [{ type: 'paragraph' }] }] },
    ] }));

    expect(element.querySelectorAll('h4')).toHaveSize(1);
    expect(element.querySelectorAll('li p br')).toHaveSize(1);
  });
});
