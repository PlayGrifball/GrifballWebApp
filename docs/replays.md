# Match replays

Halo Infinite records every match as a theater film: the game's own recording of where everyone was and what happened,
which the game plays back in its theater. The app keeps the films of league matches and decodes each into a replay the
match page can draw.

## Which matches

A match gets a film when it is a league game: reported for a season match, or for a matchmaking (Late League) match.
Pickup games that were only pulled get none. The most recently played match comes first, then the job works backwards
through the older ones.

## From Halo to a replay

The `match-films` job ([Background jobs](jobs.md)) does every step.

1. **Fetch.** It asks Halo (through the gateway, `HIUGCDiscoverySpectateByMatchId`) for the film's manifest: the
   film's format version, its length and its list of chunks. It then downloads every chunk from Halo's film storage
   (`blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/film/`, the only address it fetches from, and only when each
   chunk is exactly the size the manifest says) and keeps them as downloaded. A film is a few megabytes.
2. **Decode.** It writes the chunks to a folder under the temp folder, runs `film-replay decode` on it, and keeps the
   replay file it writes, compressed (Brotli).

3. **Court.** The replay names the map it was played on (its asset and version). The job fetches that map's file
   (`map.mvar`, from Halo's map storage beside the films', and keeps it in `Infinite.MapFiles`, since Halo may stop serving it) once, has `film-replay court` read it, and keeps the court
   with every replay on that map: each team's goal, where the ball starts, and the spawn points a team owns. A map that
   can't be fetched or read is tried again on the next run (a file it reads no court from is not kept: it may be a bad download); the replay is shown without the court's marks meanwhile.

4. **Court model.** For the theater view, the job asks the render service for a 3D model of each court: the map's
   file (the kept one) goes to its court export (a file it refuses is not kept, and is fetched again for the retry), the job looks in on the render each run, and the finished model (a GLB) is kept, one a
   map version. A render that fails, or a map the render service refuses, is asked for again after `MatchFilms:CourtModelRetryAfter`. Until the render
   service has a court export there is nothing to ask, and the theater shows the plain court.

   Each model's row keeps what it was asked with (`Recipe`: the radius, and `MapCourtModelSource.ModelVersion`, the
   version of the app's way of making models). A finished model that was asked another way than models now are (a
   smaller `MatchFilms:CourtModelRadius`, an older version, or one from before this was kept) is asked for again,
   `MatchFilms:CourtModelsPerRun` a run; the file it has is served until the new one is done. To have every model made
   again (a render service that now makes them better), raise `ModelVersion`.

   **The order.** The maps wait in a queue (`CourtModelQueue`): the map version with the most replays (with a court)
   first, ties by the map's and the version's IDs. Staff (commissioners and sysadmins) see the queue at `/court-models`
   (linked from the Commissioner Dashboard and the SysAdmin page; `GET /api/court-models`) with each model's state
   (waiting, rendering, done, failed, outdated), the games played on the map, when it was rendered and why it failed,
   and can put any map version at the very front: "Render next" (`POST court-models/{mapAssetID}/{mapVersionID}/render-next`)
   for one not rendered, failed (its retry is not waited for) or outdated, and "Render again"
   (`.../render-again`) for a finished one, which is served as it is until the new one is done. Several can be asked
   for: the newest ask goes first. An ask is a row of `Infinite.MapCourtModelPriorities` (a map nobody asked the
   render service about yet has no model row to carry it), deleted once the job has asked the render service for the
   model, or when staff take it back ("Cancel", `POST .../render-next/cancel`). One being rendered cannot be asked for.

| Table | Holds |
| --- | --- |
| `Infinite.MatchFilms` | One row a match the job has asked Halo about: saved, not at Halo, or a fetch to try again; and whether its replay is decoded, and by which decoder |
| `Infinite.MatchFilmChunks` | The film itself, a row a chunk |
| `Infinite.MatchReplays` | The replay file, with its format's version, the map the film names, and that map's court |
| `Infinite.MapFiles` | Each map version's file (`map.mvar`) as Halo gave it, kept the first time it is fetched |
| `Infinite.MapCourtModels`, `MapCourtModelFiles` | Each court's 3D model: where its render stands, and the file |
| `Infinite.MapCourtModelPriorities` | The staff's asks for a court model next (or again): the front of the job's queue, the newest ask first |

The film is kept, not only the replay, so a better decoder can read it again. Halo keeps a film for a long time but
not for ever, and the oldest matches have none left.

## The decoder

[`film-replay`](https://github.com/PlayGrifball/infinite-film-replay) is a small command-line tool, one static file in
the image. `GrifballWebApp.Server/film-replay.lock` names its version and the sha256 of each architecture's file; the
Dockerfile downloads it from that repository's release and checks it. To update it, change the version and the two
sha256 lines.

Each film row records the decoder that last tried it (the tool's `--version` line). A film is decoded when the decoder
in use is another one, so a new decoder version reads every saved film again, the most recently played first, with
nothing downloaded again.

Halo has changed the film format over the years, and the decoder reads only the versions it knows. A film in another
version is still fetched and kept (`ReplayState` `UnsupportedVersion`), and decoded once a decoder reads it.

Without the decoder (a development machine), films are still saved; the job's summary says none is decoded.
`MatchFilms:DecoderPath` points at the tool when it isn't on the PATH.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `MatchFilms:Enabled` | `true` | Whether the job fetches or decodes anything |
| `MatchFilms:MatchesPerRun` | 4 | Films one run fetches |
| `MatchFilms:DecodesPerRun` | 12 | Saved films one run decodes |
| `MatchFilms:RetryFailedAfter` | 1 hour | When a failed fetch is tried again; also how long a map that could not be fetched or read, or a render service that took no court job, is left alone (kept in memory: a restart tries once more) |
| `MatchFilms:UnavailableAfter` | 2 days | How long after a match "no such film" is taken as "not yet" and asked again, before it is Halo's last word |
| `MatchFilms:RetryRecordingAfter` | 10 minutes | When a film Halo is still writing is asked for again |
| `MatchFilms:DecoderPath` | `film-replay` | The decoder's file: a name on the PATH, or a path |
| `MatchFilms:DecodeTimeout` | 2 minutes | A decode that takes longer fails |
| `MatchFilms:MaxFilmBytes` | 256 MiB | The largest film kept |
| `MatchFilms:MaxChunkBytes` | 16 MiB | The largest chunk kept |
| `MatchFilms:MaxChunks` | 2000 | The most chunks a film may have |
| `MatchFilms:CourtsPerRun` | 50 | Replays one run gives their court |
| `MatchFilms:MaxMapBytes` | 32 MiB | The largest map file read for its court |
| `MatchFilms:CourtModels` | `true` | Whether the courts' 3D models are asked of the render service |
| `MatchFilms:CourtModelRadius` | 1000 | How far around the court its model reaches, in the game's units (10 ft): the largest the render service takes, so the whole map |
| `MatchFilms:CourtModelsPerRun` | 2 | Maps one run asks for the model of |
| `MatchFilms:CourtModelTimeout` | 2 hours | A model not finished after this long has failed |
| `MatchFilms:CourtModelRetryAfter` | 6 hours | When a failed model is asked for again |

## On the match page

A match with a replay has a Replay section (`features/matches/matchReplay`) with three views of the same replay file
(`GET matches/{matchID}/replay`), moved by one timeline, each drawing the court's marks from the match's details
(`replay.court`):

- **2D**: the court flat from above, on a canvas.
- **3D**: the court in 3D (three.js, loaded when it is turned to) with a figure in the team's color for each player, so
  jumps and launches show; the camera turns about the court, stays on a picked player, or looks straight down, or is
  flown freely.
- **Theater**: the same scene with each player's own rendered Spartan in place of their figure (their profile's model,
  with its textures made small), looked for when the view is turned to. A player without one keeps a figure.

### The player

- **The teams' colors** are the game's, by team ID: the first team (Eagle) is blue and the second (Cobra) red, as the court's
  own scoreboard has them. `teamHues` (`replayCourt.ts`) is the one place that says so, for the marks, names, outlines, the
  score and the timeline. A season match's page has other sides: home is red there and away blue, whichever team of a game
  each was.
- **The timeline** (`replayTimeline`, `replayEvents.ts`) marks what happened: the first team's marks above the line and the
  second's below. A diamond is a goal, in the color of the team that scored; a stroke is a death, in the color of the team
  of whoever died, longer for several at once; a dotted line is a round's start. A click on a mark, and the previous and
  next buttons, go to two seconds before it. A goal is put where the ball was brought in: the film counts it 18 ticks after
  that in some matches and 126 in others. Its scorer is whoever of the team had the ball last; a film that doesn't tell
  names only the team.
- **Full screen** (`replayStage`, `replayOverlay`): the picture on the whole screen with everything over it, as in a game's
  theater. The bar goes after three seconds without a move while the film plays; the score and the kills stay; one key
  hides it all. A browser without full screen for elements (an iPhone's) gets the window filled instead.
- **The free camera** (`replayFlight.ts`) catches the mouse; W A S D fly where it looks. From any other camera those keys set
  out from its very view. By touch the left thumb flies and the right one looks; a gamepad works too.
- **Clips** (`replayClips.ts`): in 3D and the theater a visitor sets camera points, each a place and a moment of the film, and
  the camera glides through them (`replayClipPath.ts`) at the playback speed they picked. Record saves a video of that, or
  without points of whatever they watch until they stop, pause or leave the tab (three minutes at most). The browser records the picture
  itself (`replayRecorder.ts`: MP4 where it can, else WebM), as large as it is on their screen and without the page's
  score, kills or buttons, and without the players' names and rings where those are
  turned off; nothing is sent to the server. K sets a point and R records, so neither needs the mouse, which the free camera holds. The film plays in real time while it records, so a computer that
  shows it haltingly records it haltingly.
- **The keys** are in `replayKeys.ts`, and H lists them. They are the player's while the focus is in it, or in full screen.
- What is shared between the page and full screen (the moment, the speed, the camera, the player picked) is in
  `replayPlayback.ts`; both show the same parts, laid out twice.

### The theater's files

- **The court's model** (`GET maps/{mapAssetID}/{mapVersionID}/court-model`) is a whole map, tens of megabytes: it is
  sent as it is read from the database, never held whole in memory. Its ETag is when it was made, and a browser asks
  about it again after five minutes: one that has the file is told so (304) without the file being read, and a model
  made again reaches every viewer. A phone asks for `?phone=true`: the model's phone copy (`PhoneContent`, made by the
  render service beside the model), the same court with its pictures already at the 256 px a phone keeps, so a phone
  never downloads or decodes the large ones; the model itself for one made before there were copies. It has a tag of
  its own.
  On a desktop, the floor and walls near the court are drawn as the game draws them: the render service gives each of
  their Forge blocks its coating (`PLAYGRIFBALL_infinite_coating`, the Spartans' armor coating; its swatches repeat
  over the block's `UV0`, `swatchTexCoord`, its masks are read through `UV1`), and `infiniteCoating.ts` draws it
  per pixel: the floor's tiles, which a baked picture of a floor 94 m long is far too small to hold. The phone copy has
  none, and shows the bake. Courts made before (`ModelVersion` 6) are made again for it.
  The light bridges (the see-through walls) are drawn the same way on a desktop: the render service gives each panel
  and the beam over it their shaders' fields and pictures (`PLAYGRIFBALL_hard_light`), and `hardLight.ts` ports both
  shaders: the pill-shaped frame, glyphs, circuits, scrolling energy and pulse of the panel, the rising glow of the beam.
  The game's colors are before its camera's exposure, which the theater stands in for with `HARD_LIGHT_EXPOSURE`.
  Behind it, on a desktop, is the game's own sky when the court's file carries the level's sky settings (`dws`, with
  the map's `mapLighting`): `gameSky.ts` ports the game's atmospheric sky shader and builds its two lookup tables on the
  GPU at load, as the game does. The values the game's native code decides (the sun's direction from the map's yaw and
  pitch, the tables' physical parameters, the exposure) are marked INFERRED or FITTED there until that code is traced. A
  phone, and a court without `dws`, keep the level's gradient sky.
- **The Spartans share their coatings' pictures.** A rendered model names them (`spartan-pictures/{id}`, the id of the
  picture's content) and does not hold them: the page asks for all it is missing in packs (`spartan-pictures?ids=`, 100 at
  most), and the browser keeps each for good by its id
  (`sharedTextures.ts`, `pictureStore.ts`). The baked look is in the file, so a phone, and the first-person arms, never ask for
  them, and a picture that is gone leaves that Spartan its baked look.
- **A Spartan on a phone** is its render's `glb-phone`: the light model with its pictures already at the 128 px a phone
  keeps (eight Spartans' 2048 px atlases decoded at once were more memory than a phone's tab has); `glb-lite` for a
  render made before there were copies.
- **The Spartans' clips** (`GET spartan-animations/{weaponClass}`: `hammer`, `sword`, `ball`, and `shared` for what no weapon changes) are the game's own
  animations, one file a weapon class (about a megabyte) and the same for every Spartan, made by the render service.
  They are kept in the database (`Infinite.SpartanClips`, `SpartanClipFiles`) by the `spartan-clips` job, like the
  court models, and the endpoint serves them from there (streamed as it reads), so the theater has them when the render
  service is down or building. The file's ETag is a hash of it, and a browser asks about it again after five minutes.
  Only while no file has ever been kept (the first visit of a new environment) is the answer a 503 with `Retry-After`,
  and that visit asks the job to run now (at most every half minute). The page asks again for clips that are not ready,
  after the wait the server names, up to ten times, then the theater keeps its fallback pose.

  The job (every minute; a run with every file kept and checked lately is one query) asks the render service for each
  class with no file, whose failed answer is due, or whose file was fetched by an older `SpartanClipsSource.Version`
  (raise it to have every file fetched again; each is served as it is until its new one is kept). The render service
  builds each class's file on demand, so after a deploy or a data change its first answer is a 503: that is not a
  failure, and the class is asked again at the render service's `Retry-After` (kept between 10 seconds and 10 minutes,
  a minute when it names none). A file the render service refuses (an older one without clips, an empty or oversize file)
  is a failed row, asked again after `SpartanClips:RetryFailedAfter`. Every `SpartanClips:RefreshEvery` (a day) a kept
  file is asked about again with the render service's ETag (`If-None-Match`; a 304 keeps it, and one that sends no ETag
  is fetched whole and compared by its hash); a newer file replaces it. A render service that does not answer, or
  refuses a refresh, leaves the kept file served and costs no error row (one warning a run). The render service's
  `crouch` variant of the clips is not used by the theater, so it is not kept.

- **The sounds** (`GET objects/sounds`) are the game's own: the hammer's and the sword's swings, lunges, blast and drawing, the
  thruster, footsteps, jumps, landings and a body's fall on the court's floor, a goal and its explosion, and the announcer (a GLB with no scene, 9.5 MB: one MP3 of every recording and one of the music, and in `extras.sounds` where each is in it and how the game plays it: how loud, how late, how it fades with distance), from the render service's
  `GET /objects/sounds`, kept and served as the ball's model is. The browser asks for them only once the visitor turns the sound on (a button in the 3D
  and theater views, or M; off until then, and remembered), and plays each when the film says so (`replaySounds.ts`), from where it
  is made, as heard from the camera. The announcer (`replayAnnouncer.ts`) says what Grifball's mode has him say of the ball and the score, to the team or the player
  it has him say it to, and the medals of the player one watches (everyone's while one watches nobody), one line after another. In the round in which either team can win the mode's own music plays (`replayMusic.ts`; the
  file's second part, streamed rather than taken apart whole). A video recorded with the sound on has it too.
- **The medals** (`GET objects/medals`) are the game's own pictures (a GLB with no scene, 0.7 MB: one WebP of all of them, and in `extras.medals` each one's
  name and place), from the render service's `GET /objects/medals`, kept and served as the ball's model is. While the camera is with a player (Follow, Third
  person, First person), the medals they earn show over the picture where the game's HUD has them, with its own motion and times (`replayMedals.ts`), asked for
  the first time the camera is with someone. A recorded video has none: it is of the 3D picture alone.
- **The ball's model** (`GET objects/ball`) is the game's own ball (a GLB of about 165 KB: the scene's node `ball`, about 0.30 m
  across, centered on its origin), made by the render service's `GET /objects/ball`. It is kept and served exactly as the
  clips are, in the same two tables under the key `ball-model` (it is no weapon class: `spartan-animations/ball` is the
  clips of a ball carrier), by the same job, daily check, 503 with `Retry-After` while nothing has ever been kept, and ETag.
  The theater asks for it once (the page keeps it) and stands it in for the gold sphere, carried and lying, sized to the
  real ball; the sphere stays until it comes, or when it cannot be read. The carrier's ring stays.

- **The first-person clips** (`GET first-person-animations/{weaponClass}`: `hammer`, `sword`, `ball`) are the game's own
  first-person animations, one file a weapon class (400 to 650 KB, no mesh: the 80 bones of the first-person skeleton),
  made by the render service's `GET /first-person-animations/{weaponClass}`. They are kept and served exactly as the
  third-person clips are, in the same two tables under the keys `fp-hammer`, `fp-sword` and `fp-ball`, by the same job,
  daily check, 503 with `Retry-After` while nothing has ever been kept, and ETag. The theater asks for them only when a
  visitor looks through a player's eyes (the first-person camera), the class that player holds first.
- **A player's first-person arms** (`GET users/{id}/spartan/fp-arms`) are the seventh file of their Spartan's render: their
  own gloves, arms and shoulders in their coating on the first-person skeleton, holding their Gravity Hammer and Energy
  Sword in their coatings (hidden until shown), as the render service's set makes them (`fp-arms`; a render without a
  stance asks for them on their own, size `fp`). Kept and served as the render's other files; see
  [First person](#first-person) for how the theater shows them.

| Table | Holds |
| --- | --- |
| `Infinite.SpartanClips` | A row a weapon class: waiting, done or failed, the app's `Version` that fetched it, the file's hash and the render service's ETag, when it was fetched and last checked, when it is asked again, and why it failed |
| `Infinite.SpartanClipFiles` | The clips file (a GLB), kept apart from the row so that reading where the clips stand does not read it |

| Setting | Default | Meaning |
| --- | --- | --- |
| `SpartanClips:Enabled` | `true` | Whether the job asks the render service for anything |
| `SpartanClips:RefreshEvery` | 1 day | How often a kept file is asked about again |
| `SpartanClips:NotReadyRetryAfter` | 1 minute | How long the render service is left alone after a 503 that names no wait |
| `SpartanClips:RetryFailedAfter` | 1 hour | When a refused class, or a refused refresh, is asked again |

### How the Spartans move

`replayAnimation.ts` picks the clips for each player at each moment from the film alone (nothing keeps time of its
own, so a replay can be scrubbed and played backward). `replayMover.ts` puts the parts below together, `replayPoser.ts`
makes one pose of them, and `replayScene.ts` puts it on the models. The rules are the game's own, read from its animation
graph; what is ours is said to be:

- **One thing at a time**: a player stands, settles, moves, sprints, flies, thrusts or is thrown (`replayActs.ts`), and goes
  from one to the next at once. What the pose before was ahead of the new one, and how fast that was changing, dies away
  over 0.2 s by the game's own curve (`replayPoses.ts`, `lagLeft`): clips are not faded into each other.
- **After a stop** the feet are put right by `idle_reset` (0.8 s) before the idle.
- **The aim** is a grid of the game's poses (`aim_*_up`, the scene's `aims` says the way of each) laid over the body for
  the way they look against the way their hips face, and a **lean** (`lean:any`) as they speed up and brake. A file
  without them has the chest turned by hand.
- **Clips as numbers**: three.js's mixer is only used for a model's own clips. The game's are read into arrays once and
  mixed there, which is less than half the time for eight players.

- **Smooth**: the film has 20 places a second in steps of 4 cm. `replayMotion.ts` smooths each life once, looking as far
  ahead as back, so nothing lags; a player is never moved more than 5 cm from where the film has them.

- **Standing, walking, running, sprinting**: by speed and by the way they go against the way they face (steps on the
  spot, a slow walk, a walk and a run, each of eight directions, blended between the nearest two; a sprint only ahead, up to 45 degrees off with the hips
  turned that way). Every moving clip is played at one stride phase, counted over the life from the clips' own stride
  lengths and set by when each clip's left foot stands (`replayStride.ts` reads it from the file: a sprint's comes down a
  seventh of a stride before a run's), so blended clips step with the same foot.
- **Feet stay where they come down** (ours: the game pins them only as one stands): the spot under a foot in the middle of its stand is worked out from the film, and
  the leg is bent to keep it there (`replayBody.ts`, a two-bone reach); feet are kept out of the floor. The same file
  turns the hips against the chest, follows the aim up and down (most with the head, by the shares of the game's own
  aiming poses), and has the knees give on landing.
- **In the air**: told per player, from the height they last stood at or stand at next (`ReplayLife.above`): on a
  raised part or in a pit they stand, and one player's fall off the court does not put the others in the air. The
  court's floor is the height the players stand at most. The airborne clip runs from the feet leaving the floor to their
  landing, however long that is. Faster over the floor than anyone runs (a thrust, a blow), they are posed as in the air.
- **A swing** plays over the body's clips, chosen by what the player was doing as they swung, and is gone by its
  clip's own end, or when something else is taken into the hands (`ready` then draws that). A throw of the ball plays
  its own clip.
- **A clip a file lacks** has another stand in (a run for a sprint, the walk that way for a run, the idle at the
  last), and the whole-body weights always add to 1: three.js gives any share left over to the model's rest pose.
- **Whose clips**: a weapon class whose own file has not come is posed with another's. What is in the hands is found
  from the model's own clips by what each shows (the sword by its blade's material), not by their names; a carrier
  the clips pose has the ball in its hand.
- **Weapons**: a Spartan's light model carries each weapon as one node under the grip bone, marked `userData.weapon` with
  the catalog's name (`Gravity Hammer`, `Energy Sword`, or the stance's own weapon). The theater finds them by that mark
  only, never by node name, and every pose sets every one of them: the film's hammer or sword when the model carries it
  (`visible` and a scale of 1), nothing else (not the stance's weapon either), and none for the ball's carrier or empty
  hands. A model rendered before the mark existed has no such nodes, and keeps the older way above (clips and what they
  show) until it is rendered again.

### How they die

The film keeps a dead player's body until the very tick they live again (4 seconds later) but sends nothing of where it
is: the game lets it fall by itself, and so does the theater. `replayDeath.ts` tells who lies dead and what killed
them, `replayDying.ts` how they go by the game's rules, `replayBodies.ts` is the ragdoll, and `replayFallen.ts` keeps each fall.

- **A direct hit** (the kill's `cause` is a weapon's or a melee) makes them limp at once, thrown from the blow: a hammer's
  gives the nearest part of the body the most and the furthest none, a blade's or the ball's mostly the part it struck.
- **Any other death** (a hammer's blast is `world` in the film: it shoves, and the mode then kills) is one of the game's
  recorded deaths, from the clips every Spartan shares (`GET spartan-animations/shared`): of the soft ones, that which
  goes the way they went. The speed they died with carries them on. At the clip's own frame (its `ragdoll`), or 0.2 s after
  their feet left the floor, they are limp and go on as the clip moved them; what they held is let go at its `drops`.
- **The ragdoll** is the game's sixteen parts with their weights, shapes and joint limits, which come in the shared file's
  scene (`extras.ragdoll`) and are not kept here. How they are moved is ours: positions first, then the speeds those moves
  amount to, 360 steps a second. A pose past a joint's limit may come back by itself but is not pushed.
- **Without the shared file** (an older render service) `replayRagdoll.ts` lets a body of 17 points fall and `replayFall.ts`
  turns the model's bones to follow it, thrown as measured from a film: 14.6 m/s from 3.5 m, 11.4 from 8.5 m.
- **The same every time**: fixed steps from the tick of the death, each kept, no chance in them. Playing,
  jumping into the middle of a fall and scrubbing backward show the same body.
- **Its cost**: nothing while nobody lies dead or once a body lies still; a fall's next steps a frame and body while it falls.
- **The court** is a floor and four walls, just outside where the players ever were: a body does not know the goals or
  what else stands there.
- **Through the eyes of a player who dies**, the camera steps back out of them and watches the body until they live again.
- **Reduced motion**: nobody is thrown; they sink down where they died.

### The hammer's blast

A Gravity Hammer's swing lands 0.6 s after the film records it (36 ticks: the time of each of 248 kills by a blast in one match), and the game
sends out its blast then. `gameHammerBlast.ts` draws it from the court file's own `effects.models.hammerBlast` (the render service's README), at the
place and along the aim its holder has at that moment, for every swing of a hammer whose holder lives to see it land:

- **the waves**: a curved sheet for each of the three shots, its pattern slid and thrown about, colored by the game's palette over its half second;
- **the streaks**: 15 that fly ahead in a cone, the same ones each time the same swing is watched;
- **the ring** that bends what is seen through it, and **the light** on what stands round it: both read the picture as drawn so far
  (`GameDisplayPass.seen`), which is copied only while a blast is out. The light is no lamp: one that comes and goes would have every shader
  made again.

A court file made before the blast was exported has none, and nothing is drawn. Not drawn: the shimmer behind each wave, its small pieces, and the kick
to the camera.

### First person

The first-person camera on a player looks through their eyes as the game's theater does: their own arms (their render's
`fp-arms`) hold what the film says, posed by the game's first-person clips. `replayFirstPerson.ts` picks the clips from
the film alone (scrubbing and pausing re-pose at once; nothing keeps time of its own) and `replayArms.ts` plays them:

- **What is held**: the ball's clips for its carrier (the ball's model hangs from the weapon root `b_c_root`, at its own
  0.30 m), the sword's or the hammer's for those weapons (the arms' own weapon node, by `userData.weapon`). Empty hands
  and a weapon Grifball has not (the spawn's rifle) draw no arms: the three first-person graphs all hold something, and a
  hold with its weapon hidden would grip air. The camera is then at the eyes as before.
- **Standing** is the `hold` clip (the pose `ready` ends on), never the game's `idle` (a raised fidget for the hammer and
  the ball). **Walking** adds the `moving` overlay by speed (over the rest pose, `AnimationUtils.makeClipAdditive`), and
  **sprinting** ahead crossfades to `sprint_loop` at the third-person sprint's speeds (7.2 to 8 m/s).
- **Actions**, each from when the film says it began, crossfaded in and out over 0.15 s, a newer one taking over from an
  older one: a swing is `melee_strike_1` and `melee_strike_2` in turn for the hammer and the ball (by the swing's count in
  the life), `melee_lunge` for the sword (`melee_lunge_airborne` off the ground); a thrust is `evade_front`, `_back`,
  `_left` or `_right` by the way it goes; a change of what is held is `ready` (`ready_initial` for the first of a life);
  a carry that ends with the thrower alive and the ball loose is `throw_weapon`, begun 0.37 s before the ball leaves the
  hand (where the clip's hand moves fastest). A landing (feet back on a floor after more than 0.6 m in the air) adds
  `land_soft`, or `land_hard` after more than 3 m.
- **The camera** is the arms' eye bone `b_camera_control`: the arms are placed so that the bone, in the standing pose, is
  at the player's eyes (1.9 m over their feet) turned the way they aim; then the camera follows the bone each frame, the
  clips' own camera motion with it. The view is 78 degrees across, the game's default.
- **Drawn over the court**: the arms are a scene of their own, lit like the court (its sky's light and its sun), drawn after
  it with the depth cleared by a camera whose near plane is 1 cm: no wall or teammate before the eye cuts into them.
  The floor does not mirror them (`gameScreenMirrors.ts`): the frame it reads is taken before they are drawn.
- **Not there yet**: a player whose render has no `fp-arms` (renders made before them) is looked through as before. Until
  a class's clips come, another class's `hold` stands in; with none, the arms stand as loaded. The arms of the last four
  players looked through are kept.

## A match as a Blender file

Commissioners and sysadmins can have a match with a replay made into a Blender file (`.blend`): "Get this match for Blender" under the
replay on its page (`POST /api/matches/{id}/blend`, then `GET` for how far it is and `GET …/blend/file` for the file, which takes a
`Range`). It holds the map, every player's Spartan on a control rig moving as in the replay, their first-person arms, the ball, the
effects, the sounds and the light.

- `MatchBlendJob` (on demand, one at a time) gathers what the match is made of into a tar on disk (`MatchBlendTar`: the replay, the map's
  file and its light probes, its court, the Spartans, the clips, the ball, the Thruster and the sounds, some 300 MB), hands it to the render service
  (`POST /matches` there) and follows it for some ten minutes. A player with no rendered Spartan, or whose render is from before there
  were first-person arms, stands in the file as a plain Mark VII.
- The render service runs this repository's replay scene to record the movement, at a commit it pins (`GRIF_COMMIT` in its Dockerfile).
  A change of how the replay moves the Spartans reaches the files once that pin is moved.
- The file stays at the render service for a week, as the job's run does here; nothing of it is in the database.
