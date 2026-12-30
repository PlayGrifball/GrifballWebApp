import { afterNextRender, ChangeDetectionStrategy, Component, computed, ElementRef, inject, input, Renderer2, viewChild } from '@angular/core';
import { EMBED_LABELS, EmbedProvider, isEmbedId } from '../richText';

/** The address of a provider's player for a video, or null while it can't be made (Twitch wants the page's own host). */
export function playerUrl(provider: EmbedProvider, id: string, host: string): string | null {
  if (!isEmbedId(provider, id))
    return null;
  const encoded = encodeURIComponent(id);
  switch (provider) {
    case 'youtube': return `https://www.youtube-nocookie.com/embed/${encoded}`;
    case 'twitchVideo': return host ? `https://player.twitch.tv/?video=v${encoded}&parent=${encodeURIComponent(host)}&autoplay=false` : null;
    case 'twitchChannel': return host ? `https://player.twitch.tv/?channel=${encoded}&parent=${encodeURIComponent(host)}&autoplay=false` : null;
  }
}

/** The video's own page, for a link where the player can't be drawn (before the page runs, or without scripts). */
export function watchUrl(provider: EmbedProvider, id: string): string | null {
  if (!isEmbedId(provider, id))
    return null;
  const encoded = encodeURIComponent(id);
  switch (provider) {
    case 'youtube': return `https://www.youtube.com/watch?v=${encoded}`;
    case 'twitchVideo': return `https://www.twitch.tv/videos/${encoded}`;
    case 'twitchChannel': return `https://www.twitch.tv/${encoded}`;
  }
}

/**
 * A YouTube or Twitch video of a post. The player's address is made here from the provider and the ID (checked again),
 * never taken from the post; the player is set up in the browser, a link to the video until then.
 */
@Component({
  selector: 'app-rich-text-embed',
  templateUrl: './richTextEmbed.component.html',
  styleUrl: './richTextEmbed.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RichTextEmbedComponent {
  private readonly renderer = inject(Renderer2);

  readonly provider = input.required<EmbedProvider>();
  readonly id = input.required<string>();

  readonly label = computed(() => EMBED_LABELS[this.provider()]);
  readonly link = computed(() => watchUrl(this.provider(), this.id()));
  private readonly frame = viewChild.required<ElementRef<HTMLElement>>('frame');

  constructor() {
    // In the browser only: Twitch plays only on a page it is told the host of
    afterNextRender(() => this.drawPlayer());
  }

  /** The player is made as an element with its address set directly: Angular's template binding takes no address for an iframe. */
  private drawPlayer(): void {
    const src = playerUrl(this.provider(), this.id(), window.location.hostname);
    if (!src)
      return;
    const iframe = this.renderer.createElement('iframe') as HTMLIFrameElement;
    this.renderer.setAttribute(iframe, 'src', src);
    this.renderer.setAttribute(iframe, 'title', this.label());
    this.renderer.setAttribute(iframe, 'loading', 'lazy');
    this.renderer.setAttribute(iframe, 'allow', 'fullscreen; picture-in-picture');
    this.renderer.setAttribute(iframe, 'allowfullscreen', '');
    this.renderer.setAttribute(iframe, 'referrerpolicy', 'strict-origin-when-cross-origin');
    this.renderer.setAttribute(iframe, 'sandbox', 'allow-scripts allow-same-origin allow-presentation allow-popups');
    this.frame().nativeElement.replaceChildren(iframe);
  }
}
