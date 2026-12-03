import { isEmbedId, isLinkable, parseSiteUrl, parseVideoUrl } from './richText';

describe('isLinkable', () => {
  for (const href of ['https://example.com', 'HTTP://example.com/a', '/seasons', '/season/12?tab=schedule'])
    it(`takes ${href}`, () => expect(isLinkable(href)).toBeTrue());

  for (const href of ['javascript:alert(1)', '//example.com', 'seasons', 'https://', 'https://a b', '/\\example.com', 'https://[', '/a\u0001', `/${'a'.repeat(2000)}`])
    it(`refuses ${JSON.stringify(href)}`, () => expect(isLinkable(href)).toBeFalse());
});

describe('parseVideoUrl', () => {
  const youtube = (id: string) => ({ provider: 'youtube' as const, id });
  for (const [address, expected] of [
    ['https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=5', youtube('dQw4w9WgXcQ')],
    ['https://youtu.be/dQw4w9WgXcQ?si=x', youtube('dQw4w9WgXcQ')],
    ['youtube.com/shorts/dQw4w9WgXcQ', youtube('dQw4w9WgXcQ')],
    ['https://m.youtube.com/live/dQw4w9WgXcQ', youtube('dQw4w9WgXcQ')],
    ['https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ', youtube('dQw4w9WgXcQ')],
    ['https://www.twitch.tv/videos/123456789', { provider: 'twitchVideo', id: '123456789' }],
    ['https://twitch.tv/grifball', { provider: 'twitchChannel', id: 'grifball' }],
  ] as const)
    it(`reads ${address}`, () => expect(parseVideoUrl(address)).toEqual(expected));

  for (const address of ['', 'nonsense', 'https://vimeo.com/123', 'https://www.youtube.com/watch?v=short', 'https://www.youtube.com/channel/abc', 'https://www.youtube.com/watch',
    'https://twitch.tv/videos/abc', 'https://twitch.tv/videos', 'https://twitch.tv/directory', 'https://twitch.tv/grifball/clip/x', 'file:///youtu.be/dQw4w9WgXcQ', 'https://evil.example/youtube.com/watch?v=dQw4w9WgXcQ'])
    it(`refuses ${JSON.stringify(address)}`, () => expect(parseVideoUrl(address)).toBeNull());
});

describe('parseSiteUrl', () => {
  for (const [address, expected] of [
    ['/season/12', { kind: 'season', id: 12 }],
    ['https://grifball.xyz/season/12/teams?x=1', { kind: 'season', id: 12 }],
    ['/season/12/team/5', { kind: 'team', id: 5 }],
    ['http://localhost:4300/profile/7#top', { kind: 'player', id: 7 }],
    ['/seasonmatch/31', { kind: 'match', id: 31 }],
  ] as const)
    it(`reads ${address}`, () => expect(parseSiteUrl(address)).toEqual(expected));

  for (const address of ['', '/seasons', '/season/abc', '/season/0', '/profile/', '/chat', 'nonsense', '/season/99999999999999999999'])
    it(`refuses ${JSON.stringify(address)}`, () => expect(parseSiteUrl(address)).toBeNull());
});

describe('isEmbedId', () => {
  it('takes each provider its own kind of ID', () => {
    expect(isEmbedId('youtube', 'dQw4w9WgXcQ')).toBeTrue();
    expect(isEmbedId('youtube', 'x')).toBeFalse();
    expect(isEmbedId('twitchVideo', '12')).toBeTrue();
    expect(isEmbedId('twitchVideo', 'v12')).toBeFalse();
    expect(isEmbedId('twitchChannel', 'abc')).toBeTrue();
    expect(isEmbedId('twitchChannel', 'a b')).toBeFalse();
  });

describe('parseVideoUrl without an ID', () => {
  it('finds none in a short address or an embed path with nothing after it', () => {
    expect(parseVideoUrl('https://youtu.be/')).toBeNull();
    expect(parseVideoUrl('https://www.youtube.com/embed')).toBeNull();
    expect(parseVideoUrl('https://www.youtube.com/embed/')).toBeNull();
  });
});
});
