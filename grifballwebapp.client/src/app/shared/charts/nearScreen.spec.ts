import { scrollingBox, whenNearScreen } from './nearScreen';

describe('whenNearScreen', () => {
  const added: HTMLElement[] = [];
  const frames = async (n: number) => {
    for (let i = 0; i < n; i++) await new Promise(resolve => requestAnimationFrame(resolve));
  };

  /**
   * An element in a 200 px box that scrolls on its own, as the site's content does in mat-sidenav-content, `below` px
   * under the box's bottom edge (above it, if negative: on screen), with more of the box below it.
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

  afterEach(async () => {
    added.splice(0).forEach(element => element.remove());
    window.scrollTo(0, 0);
    // That scroll's event, if any, before the next test watches for one
    await frames(2);
  });

  for (const scrollMargin of [true, false]) {
    const how = scrollMargin ? 'with scrollMargin' : 'where scrollMargin is not supported (its scroll box as the root)';

    it(`says so at once for an element on the screen, ${how}`, async () => {
      const { element } = inScrollBox(-100);
      let near = 0;
      whenNearScreen(element, () => near++, new AbortController().signal, scrollMargin);
      await frames(5);
      expect(near).toBe(1);
    });

    it(`says so for an element within 200 px of the screen in its own scroll box once the visitor scrolls, not before, ${how}`, async () => {
      const { box, element } = inScrollBox(150);
      let near = 0;
      whenNearScreen(element, () => near++, new AbortController().signal, scrollMargin);
      await frames(5);
      expect(near).toBe(0);
      // Scrolled 10 px: 140 px under the box's edge, still off the screen
      box.scrollTop = 10;
      await frames(5);
      expect(near).toBe(1);
    });

    it(`says nothing while it is further than 200 px from the screen, and once when it comes nearer, ${how}`, async () => {
      const { box, element } = inScrollBox(400);
      let near = 0;
      whenNearScreen(element, () => near++, new AbortController().signal, scrollMargin);
      box.scrollTop = 10;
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

  it('starts the head start on a scroll of the page too', async () => {
    const element = document.createElement('div');
    element.style.cssText = 'height: 50px; margin-top: calc(100vh + 150px); margin-bottom: 200vh;';
    document.body.prepend(element);
    added.push(element);
    let near = 0;
    whenNearScreen(element, () => near++, new AbortController().signal);
    await frames(5);
    expect(near).toBe(0);
    window.scrollTo(0, 10);
    await frames(5);
    expect(near).toBe(1);
  });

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
    const { element } = inScrollBox(-100);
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
