import { Extension, Extensions } from '@tiptap/core';
import Heading from '@tiptap/extension-heading';
import { BulletList, ListItem, ListKeymap, OrderedList } from '@tiptap/extension-list';
import Bold from '@tiptap/extension-bold';
import Document from '@tiptap/extension-document';
import HardBreak from '@tiptap/extension-hard-break';
import Image from '@tiptap/extension-image';
import Italic from '@tiptap/extension-italic';
import Link from '@tiptap/extension-link';
import Paragraph from '@tiptap/extension-paragraph';
import Text from '@tiptap/extension-text';
import { FontFamily, FontSize, TextStyle } from '@tiptap/extension-text-style';
import { Dropcursor, Gapcursor, TrailingNode, UndoRedo } from '@tiptap/extensions';
import { FONT_FAMILIES, FONT_SIZES, HEADING_LEVELS, isLinkable, offered, RichTextOption } from '../richText';
import { Embed, SiteCard } from './nodes';

/** Only uploaded images: one pasted from another page is left out (the server refuses it). */
const UploadedImage = Image.extend({
  parseHTML: () => [{ tag: 'img[src^="/api/blog/images/"]' }],
});

/** A list item of paragraphs: no list inside a list (the server keeps none). */
const FlatListItem = ListItem.extend({ content: 'paragraph+' });

/** A text style that takes from pasted text only the values offered: the server drops any other. */
function offeredOnly(extension: Extension, attribute: 'fontSize' | 'fontFamily', options: readonly RichTextOption[]): Extension {
  return extension.extend({
    addGlobalAttributes() {
      return this.parent!().map(group => ({
        ...group,
        attributes: {
          ...group.attributes,
          [attribute]: { ...group.attributes[attribute], parseHTML: (element: HTMLElement) => offered(options, element.style[attribute]) },
        },
      }));
    },
  });
}

/** What a post can hold, and nothing more: pasted content keeps only this (the server's RichTextContent). */
export function richTextExtensions(): Extensions {
  return [
    Document, Paragraph, Text, HardBreak, Bold, Italic,
    Heading.configure({ levels: [...HEADING_LEVELS] }), BulletList, OrderedList, FlatListItem, ListKeymap,
    Embed, SiteCard,
    TextStyle, offeredOnly(FontSize, 'fontSize', FONT_SIZES), offeredOnly(FontFamily, 'fontFamily', FONT_FAMILIES),
    Link.configure({ openOnClick: false, isAllowedUri: url => isLinkable(url) }),
    UploadedImage,
    UndoRedo, Dropcursor, Gapcursor, TrailingNode,
  ];
}
