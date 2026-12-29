import { ComponentFixture, TestBed } from '@angular/core/testing';
import { EmbedProvider } from '../richText';
import { RichTextEmbedComponent, playerUrl, watchUrl } from './richTextEmbed.component';

describe('playerUrl', () => {
  it("makes each provider's player address from its ID", () => {
    expect(playerUrl('youtube', 'dQw4w9WgXcQ', '')).toBe('https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ');
    expect(playerUrl('twitchVideo', '123', 'grifball.xyz')).toBe('https://player.twitch.tv/?video=v123&parent=grifball.xyz&autoplay=false');
    expect(playerUrl('twitchChannel', 'grifball', 'grifball.xyz')).toBe('https://player.twitch.tv/?channel=grifball&parent=grifball.xyz&autoplay=false');
  });

  it('makes none for an ID the provider does not give, or for Twitch without a host', () => {
    expect(playerUrl('youtube', '../../x', '')).toBeNull();
    expect(playerUrl('twitchVideo', '123', '')).toBeNull();
    expect(playerUrl('twitchChannel', 'grifball', '')).toBeNull();
    expect(playerUrl('vimeo' as EmbedProvider, '123', 'x')).toBeNull();
  });
});

describe('watchUrl', () => {
  it("is the video's own page", () => {
    expect(watchUrl('youtube', 'dQw4w9WgXcQ')).toBe('https://www.youtube.com/watch?v=dQw4w9WgXcQ');
    expect(watchUrl('twitchVideo', '123')).toBe('https://www.twitch.tv/videos/123');
    expect(watchUrl('twitchChannel', 'grifball')).toBe('https://www.twitch.tv/grifball');
    expect(watchUrl('youtube', 'bad')).toBeNull();
  });
});

describe('RichTextEmbedComponent', () => {
  let fixture: ComponentFixture<RichTextEmbedComponent>;

  async function show(provider: EmbedProvider, id: string): Promise<HTMLElement> {
    fixture = TestBed.createComponent(RichTextEmbedComponent);
    fixture.componentRef.setInput('provider', provider);
    fixture.componentRef.setInput('id', id);
    // Out of sight, so the lazy player isn't fetched in a test
    (fixture.nativeElement as HTMLElement).style.display = 'none';
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('sets up a sandboxed, titled player, and keeps a link to the video', async () => {
    const element = await show('twitchChannel', 'grifball');

    const frame = element.querySelector('iframe')!;
    expect(frame.getAttribute('src')).toBe(`https://player.twitch.tv/?channel=grifball&parent=${location.hostname}&autoplay=false`);
    expect(frame.getAttribute('title')).toBe('Twitch channel');
    expect(frame.getAttribute('sandbox')).toContain('allow-scripts');
    expect(element.querySelector('a')!.getAttribute('href')).toBe('https://www.twitch.tv/grifball');
  });

  it('draws no player, and no link, for an ID the provider does not give', async () => {
    const element = await show('youtube', 'x');

    expect(element.querySelector('iframe')).toBeNull();
    expect(element.querySelector('a')).toBeNull();
  });
});
