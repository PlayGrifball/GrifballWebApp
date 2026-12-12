import { scrollingBox, whenNearScreen } from './nearScreen';

describe('whenNearScreen', () => {
  const added: HTMLElement[] = [];
  const frames = async (n: number) => {
    for (let i = 0; i < n; i++) await new Promise(resolve => requestAnimationFrame(resolve));
  };

  /**
   * An element in a 200 px box that scrolls on its own, as the site's content does in mat-sidenav-content, `below` px
   * under the box's bottom edge, with more of the box below it.
   */
  function inScrollBox(below: number): { box: HTMLElement; element: HTMLElement } {
    const box = document.createElement('div');
    box.style.cssText = 'height: 200px; overflow: auto;';
    const element = document.createElement('div');
    element.style.cssText = `height: 50px; margin-top: ${200 + below}px; margin-bottom: 1000px;`;
    box.appendChild(element);
    document.body.prepend(box);
    added.push(box);
    return { box, element };
  }

  // Each spec starts at the top of the page, with no scroll going on: a smooth scroll an earlier spec started (in any
  // file) goes on after it, and would move the scroll box off the screen. An instant scroll ends one.
  beforeEach(() => window.scrollTo({ top: 0, behavior: 'instant' }));

  afterEach(() => {
    added.splice(0).forEach(element => element.remove());
    window.scrollTo({ top: 0, behavior: 'instant' });
  });

  for (const scrollMargin of [true, false]) {
    const how = scrollMargin ? 'with scrollMargin' : 'where scrollMargin is not supported (its scroll box as the root)';

    it(`says so when an element in its own scroll box comes within 200 px of the screen, ${how}`, async () => {
      const { element } = inScrollBox(150);
      let near = 0;
      whenNearScreen(element, () => near++, new AbortController().signal, scrollMargin);
      await frames(5);
      expect(near).toBe(1);
    });

    it(`says nothing while it is further than 200 px from the screen in its scroll box, and once it comes nearer, ${how}`, async () => {
      const { box, element } = inScrollBox(400);
      let near = 0;
      whenNearScreen(element, () => near++, new AbortController().signal, scrollMargin);
      await frames(5);
      expect(near).toBe(0);
      box.scrollTop = 250;
      await frames(5);
      expect(near).toBe(1);
      // Once only
      box.scrollTop = 0;
      await frames(3);
      box.scrollTop = 250;
      await frames(3);
      expect(near).toBe(1);
    });
  }

  it('stops watching when its signal is aborted', async () => {
    const { box, element } = inScrollBox(400);
    let near = 0;
    const watching = new AbortController();
    whenNearScreen(element, () => near++, watching.signal, false);
    await frames(3);
    watching.abort();
    box.scrollTop = 250;
    await frames(5);
    expect(near).toBe(0);
  });

  it('watches nothing when its signal is already aborted', async () => {
    const { element } = inScrollBox(0);
    let near = 0;
    const watching = new AbortController();
    watching.abort();
    whenNearScreen(element, () => near++, watching.signal);
    await frames(5);
    expect(near).toBe(0);
  });
});

describe('scrollingBox', () => {
  it('is the nearest box around the element that scrolls up and down', () => {
    const outer = document.createElement('div');
    outer.style.cssText = 'height: 100px; overflow-y: auto;';
    const sideways = document.createElement('div');
    sideways.style.cssText = 'overflow-x: auto; overflow-y: hidden;';
    const element = document.createElement('div');
    sideways.appendChild(element);
    outer.appendChild(sideways);
    document.body.appendChild(outer);
    try {
      expect(scrollingBox(element)).toBe(outer);
    } finally {
      outer.remove();
    }
  });

  it('is none for an element only the page scrolls', () => {
    const element = document.createElement('div');
    document.body.appendChild(element);
    try {
      expect(scrollingBox(element)).toBeNull();
    } finally {
      element.remove();
    }
  });
});
