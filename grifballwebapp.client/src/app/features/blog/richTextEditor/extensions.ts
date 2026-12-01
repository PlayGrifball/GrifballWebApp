import { Extensions } from '@tiptap/core';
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
import { isLinkable } from '../richText';

/** Only uploaded images: one pasted from another page is left out (the server refuses it). */
const UploadedImage = Image.extend({
  parseHTML: () => [{ tag: 'img[src^="/api/blog/images/"]' }],
});

/** What a post can hold, and nothing more: pasted content keeps only this (the server's BlogContent). */
export function richTextExtensions(): Extensions {
  return [
    Document, Paragraph, Text, HardBreak, Bold, Italic,
    TextStyle, FontSize, FontFamily,
    Link.configure({ openOnClick: false, isAllowedUri: url => isLinkable(url) }),
    UploadedImage,
    UndoRedo, Dropcursor, Gapcursor, TrailingNode,
  ];
}
