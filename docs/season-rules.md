# Season rules

Each season has the rules it is played under: a rich text page staff write on the site, publish, and can start from another
season's. They are not [the scheduling rules](database.md) (the numbers a match's time is checked against).

## Who does what

| Who | Can |
|---|---|
| Anyone | Read a published season's rules at `/season/:seasonID/rules` (a tab of the season's pages once it has published rules, and a link on the seasons page to the current season's once it has some), `/season rules` on Discord, `get_season_rules` for agents |
| Commissioners and sysadmins (`SiteRoles.Staff`) | Also read a draft; write, publish and unpublish at `/seasonRulesEdit/:seasonID` (Commissioner area, linked from the season editor and the dashboard), `/admin rules publish\|unpublish` on Discord, `publish_season_rules` for agents; copy another season's rules |

The text itself comes from the league: the site has none of its own, and ships none, not even as example data. It starts empty:
no tab or link leads to a season's rules until it has published some, and the page itself (`/season/:seasonID/rules`) then says
there are no rules yet.

## How it is kept

- `SeasonRules` (Domain, League context; table `Event.SeasonRules`, with its row history) is one row a season: the document
  and when it was published (null: a draft only staff see). A season with no row has no rules. It cascades with its season.
- The document is the blog's: a TipTap JSON document that `RichTextContent.Clean` (the Domain's shared kernel) cleans, never
  HTML. The client draws it element by element (`shared/richText`), so there is nothing to inject. Images are the blog's
  uploads (`/api/blog/images/{guid}`); the `blog-image-cleanup` job keeps the ones a season's rules hold.
- Rules are **a copy**, never shared: `SeasonRules.CopyOf` / `CopyFrom` take the text as an unpublished draft, so editing next
  season's never changes an old season's. The season editor's "Copy from another season" has a *Rules* choice
  (`SeasonDto.CopyRules`), and the rules editor has its own "Start from another season's rules".
- Editing published rules changes them for everyone at once; unpublishing makes them a draft again.
- Two staff writing at once can't silently overwrite one another: the rules have a `Version` (a concurrency token) that changes with
  every change. A save, publish, unpublish or copy from the editor sends the version it read, and one from an older version is a
  409 ("Someone else changed these rules"); so are two first drafts at once. The editor then keeps the typed text, says the rules
  changed under it (also when the change arrives live), and lets the writer keep their text (the next save replaces the other's)
  or take the other's version. A later read that finds nothing (signed out in another tab) is not a change by someone else: the editor and the typed text stay, and the page says the rules can't be read now. `/admin rules` and `publish_season_rules` publish the rules as they are.
- The season form's "Copy Rules" is off for a season copied from that has no rules; and it never replaces rules the season has
  unasked: it warns and needs "Replace this season's rules" ticked (`SeasonDto.ReplaceRules`), the server refusing otherwise; a refused save says why and reads the season's rules again, so the warning and the box appear.
- Headings on the page have an address of their own (`#section-rules-of-play`) and a link, so a part of the rules can be linked to.
  Opened from a link on another page, it scrolls to the heading once the text is drawn, and each link names its heading for screen readers.
  The page is rendered by the server like every other.
- Lists show their bullets and numbers on the rules page and in its editor ("see rule 3"); the blog's lists look as they did (`listMarkers` on the rich text content and editor).

## API

| Endpoint | Who | |
|---|---|---|
| `GET /api/seasons/{seasonID}/rules` | anyone | The published rules; staff get a draft too. No rules to show: 200 with no content |
| `POST /api/seasons/{seasonID}/rules` | staff | Saves the text (a new draft, or over the rules there), from the `version` read; 409 for an older one |
| `POST /api/seasons/{seasonID}/rules/publish`, `/unpublish` | staff | `{ version }`; 409 for an older one |
| `POST /api/seasons/{seasonID}/rules/copy` | staff | `{ fromSeasonID, version }`: a draft copy of that season's rules, replacing the rules at `version` |

`GET /api/seasons/{id}/summary` has `hasRules` (published), which shows the rules tab.

## The rest of the site

- **Staff audit log:** `SeasonRulesChanged` (written, published, unpublished, copied) is kept, linking to the rules page
  ([staff audit log](staff-audit-log.md)).
- **Live updates:** the event updates the season's topic, so the tab and the page change by themselves.
- **Dashboard:** the season's checklist has an optional "Rules published" item (`SeasonCheckDto.Optional`, shown as "optional",
  never urgent and never among what needs attention) from the time signups open until the playoffs end (not before, and not
  for a season that has ended or is the archive's).
- **Discord:** `/season rules` shows the published text as an embed; a text over about 3000 characters is cut at a paragraph
  with a link to all of it. `/admin rules publish|unpublish` are staff's.
- **Agents:** `get_season_rules` (open to everyone) and `publish_season_rules` (staff), see [MCP server](mcp-server.md).
