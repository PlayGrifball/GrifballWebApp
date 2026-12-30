import { Node } from '@tiptap/core';
import { EMBED_LABELS, EmbedProvider, isEmbedId, SITE_CARD_LABELS, SiteCardKind } from '../richText';

/**
 * A video of a post (YouTube or Twitch) as a box in the editor: the player is the page's, made from the provider and the
 * ID alone (RichTextEmbeds).
 */
export const Embed = Node.create({
  name: 'embed',
  group: 'block',
  atom: true,
  draggable: true,
  addAttributes() {
    return { provider: { default: null }, id: { default: null } };
  },
  parseHTML() {
    return [{
      tag: 'div[data-embed]',
      getAttrs: element => {
        const { embed: provider, id = '' } = (element as HTMLElement).dataset as { embed: EmbedProvider, id?: string };
        return provider in EMBED_LABELS && isEmbedId(provider, id) ? { provider, id } : false;
      },
    }];
  },
  renderHTML({ node }) {
    const provider = node.attrs['provider'] as EmbedProvider;
    return ['div', { 'data-embed': provider, 'data-id': node.attrs['id'], class: 'block-box' }, `${EMBED_LABELS[provider]}: ${node.attrs['id']}`];
  },
});

/** A card of one of the site's pages as a box in the editor: the page draws it with the page's own name. */
export const SiteCard = Node.create({
  name: 'siteCard',
  group: 'block',
  atom: true,
  draggable: true,
  addAttributes() {
    return { kind: { default: null }, id: { default: null } };
  },
  parseHTML() {
    return [{
      tag: 'div[data-card]',
      getAttrs: element => {
        const { card: kind, id: text } = (element as HTMLElement).dataset as { card: SiteCardKind, id?: string };
        const id = Number(text);
        return kind in SITE_CARD_LABELS && Number.isSafeInteger(id) && id > 0 ? { kind, id } : false;
      },
    }];
  },
  renderHTML({ node }) {
    const kind = node.attrs['kind'] as SiteCardKind;
    return ['div', { 'data-card': kind, 'data-id': node.attrs['id'], class: 'block-box' }, `${SITE_CARD_LABELS[kind]} card: #${node.attrs['id']}`];
  },
});
