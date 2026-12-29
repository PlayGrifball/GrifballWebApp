# Blog

The site's blog is at `/blog`: posts written in a "what you see is what you get" editor, read by everyone.

## Who does what

| Who | Can |
|---|---|
| Anyone | Read published posts and their comments, follow the Atom feed (`/api/blog/feed.xml`) |
| Players (and writers, commissioners, sysadmins) | Comment: ten comments in ten minutes at most; delete their own |
| **Writers** (the Writer role), commissioners, sysadmins | Write, edit, publish, unpublish and delete posts; see drafts; upload images; delete any comment |

A sysadmin gives the **Writer** role on the user's edit page (Roles), like the others. A writer needs no other role.

## The editor

The editor and the way a document is drawn are not the blog's alone: a season's rules are written with the same editor and drawn the same way
([season rules](season-rules.md)). Their code is in `shared/richText` on the client and `RichTextContent` in the Domain's `Shared` folder.

Text, bold, italic, links, headings (1 to 3), bulleted and numbered lists, text sizes and fonts from a fixed list, images,
YouTube and Twitch videos, and cards of the site's pages. Images are picked, pasted or dropped; a video or a card is
added from its address (a YouTube or Twitch link; `/season/12`, `/season/12/team/5`, `/profile/7` or `/seasonmatch/31`).
A card is named by the page it points to when it is read.

A post is a draft until published. Publishing it announces it once in the Discord blog channel, whatever happens to it
after.

## How a post is kept

A post's content is a JSON document (what TipTap writes), never HTML. `RichTextContent.Clean` (the Domain's shared kernel) keeps only the
nodes, marks, sizes and fonts listed there and drops the rest; the page draws the document element by element, so there is
nothing to inject. Links must be web addresses or paths on this site. A video is kept as its provider and ID only
(`RichTextEmbeds`): the page makes the player's address (`youtube-nocookie.com`, `player.twitch.tv`) from them, so only those
players can be on a page. A card is a kind (season, team, player, match) and a number.

Images are kept in the database (`Blog.BlogImages`; PNG, JPEG, GIF or WebP, 5 MB, typed by their bytes, never SVG), with
random addresses (`/api/blog/images/{guid}`): a draft's images can't be found by counting, though anyone with the
address can read one. The `blog-image-cleanup` job ([jobs](jobs.md)) deletes images no post holds a day after they were
uploaded.

Comments are plain text (2000 characters), kept in `Blog.BlogComments` with the user who wrote them (the audit columns).

## Link previews

Each post sets its own title, description (the start of its text) and image (its first image) for link previews
(Open Graph and Twitter tags, `shared/pageMeta.ts`), so a link in Discord shows the post. A post without an image shows the
site's picture.

## Settings

`Discord:BlogChannel` (a channel ID, quoted in the chart's values) is where new posts are announced; leave it unset and nothing
is announced. `BaseUrl` makes the post's address in the announcement and in the feed.
