import { inject, InjectionToken } from '@angular/core';
import { AppLog } from '@core/telemetry/appLog';
import { HudColors } from '@shared/charts/hudColors';
import { asLevelSky, gameSkyMesh, readGameSky, SkyRenderer, sunInScene } from './gameSky';
import { ballMarks, DISPLAY_KEEPS } from './gameBallMarks';
import { holdCourtGlow } from './gameGlow';
import { gameScoreboard, ScoreboardView } from './gameScoreboard';
import { canBloom } from './gameBloom';
import { reverseDepth } from './gameDepth';
import { DisplayRenderer, GAME_EXPOSURE_EV, GameDisplayPass, gameDisplayPass, readGameDisplay } from './gameDisplay';
import { gameBeams, hash, readGameBeams } from './gameBeams';
import { gameEffects, readGameEffects } from './gameEffects';
import { kickCamera } from './gameGoalAir';
import { Explosion, gameGoalExplosion, GoalExplosions, readGoalExplosion } from './gameGoalExplosion';
import { blastsAt, gameHammerBlast, HammerBlasts, readHammerBlast } from './gameHammerBlast';
import { cardTimer, gameScale } from './gameScale';
import { behindUniforms, lookBehind } from './gameSoftEdges';
import { Batches, batchPieces, canBatch, partsTurned } from './gameBatches';
import { gameBanners, readGameBanners } from './gameBanner';
import { isFarPiece, keepFarMeshes } from './gameFar';
import { partSides, partSkinned } from './gameBothSides';
import { canCompile, compileAhead, Pass, standIns } from './gameCompile';
import { canShareDepth, DepthFirst, depthFirst, overDepth, startWithDepth } from './gameDepthFirst';
import { FarCopies, farCopies, mayBeSet, mayJoin, oneOf, setOfOne } from './gameFarCopies';
import { frameView } from './gameFrameView';
import { canKeepShadows, castHidden, castMoving, HIDDEN_LAYER, keepShadows, KeptShadows, SHADOW_BIAS_TEXELS, texelOf } from './gameShadowKeep';
import { castShadowMeshes } from './gameShadowMeshes';
import { joinShader } from './shaderPatch';
import { sameLooks } from './gameFewerShaders';
import { isShape, joinShapes, shapeOf } from './gameWhole';
import { Crowd, makeCrowd } from './replayCrowd';
import { AsItWas, asItWas } from './asItWas';
import { cardTurns } from './cardTurns';
import { applyGamePanes } from './gamePanes';
import { applyGameRocks } from './gameRocks';
import { phoneLakes } from './gamePhoneLake';
import { coatedMaterials, withGameNormals } from './gameNormals';
import { fogTheSky, GAME_FOG_ACTIVE, gameFogUniforms, readGameFog, withGameFog } from './gameFog';
import { gameStarsMesh, readGameStars, starsThroughFog, starsView } from './gameStars';
import { gameNebulaMesh, readGameNebula } from './gameNebula';
import { cubeFilter, filteredCubeInSteps } from './gameCubeFilter';
import { gameCubemapUniforms, globalSurroundings, readGameCubemap, showCubemap, Surroundings, withGameCubemap } from './gameCubemap';
import { gameCloudUniforms, readGameCloudShadows, withGameCloudShadows } from './gameCloudShadows';
import { gameStream, readGameStream } from './gameStream';
import { GameEffectMask, gameEffectMask, MaskRenderer } from './gameEffectMask';
import { gameScreenMirrors } from './gameScreenMirrors';
import { GameTemporal, gameTemporal, TemporalRenderer } from './gameTemporal';
import { AoRenderer, GameAo, gameAo, unshadedLayers } from './gameAo';
import { gameProbes, gameProbeUniforms, readGameLightProbes } from './gameProbes';
import { gameWater, readGameWater, WaterRenderer } from './gameWater';
import { gameLights } from './gameLights';
import { LightParts, LightSwitch, lightSwitch, OwnLight } from './gameOwnLight';
import { gameAmbientUniforms, readGameAmbient, withGameAmbient } from './gameAmbient';
import { gameDiffuseUniforms, withGameDiffuse, withGameDiffuseChunk } from './gameDiffuse';
import { BAKED_CUBEMAP_HEIGHT, GameBakedUniforms, gameBakedUniforms, withGameBakedMirrors } from './gameBakedMirrors';
import { GAME_VOLUME_FOG, gameVolumeUniforms, GameReflectionVolume, GameVolumeUniforms, readGameReflectionVolumes, showVolume, VOLUME_AFTER_FRAMES, volumeInScene, withGameReflectionVolume, withTheCourtAlone } from './gameReflectionVolume';
import { applyEnergySwords, applyHardLights, BladeView, exposeLightBeams, applyInfiniteCoatings, boundsOf, hardLightSort, joinCoatedParts, keepInView, onPhone, releaseDecodedPictures, releaseModel, SceneGraphicsFactory, sharedPictures, sharedTextures, sharpenTextures, shrinkTextures, textureMegabytes, webglGraphics } from '../../players';
import { BallPlace } from './replayBall';
import { PlayerMoment, Replay, ReplayCourt, ReplayPlayer } from './replayFile';
import { teamColor } from './replayCourt';
import { Gait, gaitAt, strideFeet } from './replayGait';
import { explosionsOf } from './replayGoals';
import { CameraShot, chaseShot, eyeFieldOfView, eyeHeight, eyeShot, Triple } from './replayCamera';
import type { ReplayFlight } from './replayFlight';
import { createFirstPersonArms, FirstPersonPose } from './replayArms';
import { firstPersonLayers, firstPersonMotion, firstPersonWeapon } from './replayFirstPerson';
import { ClipFacts, HeldClass, heldClassOf, WeaponClass, weaponClassOf } from './replayAnimation';
import { asPosed, BodyBones, bodyBones, bodyMover } from './replayBody';
import { helmetCameras, wearCamera } from './replayHelmet';
import { handPoses, PosedBones, posedBones, PoseHandle, poseHandles } from './replayPosing';
import { deathAt } from './replayDeath';
import { measureWeapon } from './replayFall';
import { fallenBodies } from './replayFallen';
import { playerMover, SetOf } from './replayMover';
import { Ragdoll } from './replayBodies';
import { DeathLibrary, RecordedDeath } from './replayDying';
import { modelBones, Pose, poseOf, putPose } from './replayPoses';
import { PoseFacts, poseLibrary, readPoses, spartanPoser } from './replayPoser';
import { Footfall, footfallsOf } from './replayStride';
import { bodyOnly, heldClips, showWeapon, weaponNodes } from './replayHeld';
import { StowedWeapons, stowWeapons } from './replayStowed';
import { thrusterIn, wearThruster } from './replayThruster';
import { gameGrazingUniforms, withGameGrazing } from './gameReflections';
import { GROUND_TINT, HEMISPHERE_GROUND, HEMISPHERE_INTENSITY, HEMISPHERE_SKY, linear, readEnvironment, SKY_TINT, skyBackground, SUN_DISTANCE_SPANS, sunDirection, sunIntensity } from './replaySky';

type Three = typeof import('three');
type GLTF = import('three/examples/jsm/loaders/GLTFLoader.js').GLTF;
type CSM = import('three/examples/jsm/csm/CSM.js').CSM;
type Material = InstanceType<Three['Material']>;
type Texture = InstanceType<Three['Texture']>;
type Object3D = InstanceType<Three['Object3D']>;
type Group = InstanceType<Three['Group']>;
type Mesh = InstanceType<Three['Mesh']>;
type InstancedMesh = InstanceType<Three['InstancedMesh']>;
type SkinnedMesh = InstanceType<Three['SkinnedMesh']>;
type Box3 = InstanceType<Three['Box3']>;
type Quaternion = InstanceType<Three['Quaternion']>;
type AnimationClip = InstanceType<Three['AnimationClip']>;
type AnimationMixer = InstanceType<Three['AnimationMixer']>;
type AnimationAction = NonNullable<ReturnType<AnimationMixer['clipAction']>>;

/** What a weapon class's file says of each of its clips, by name, and where the feet come down in it. */
interface ClipSet { facts: Map<string, ClipFacts>, falls: Map<string, Footfall> }
/** A file of the game's clips: a weapon class's, or what every Spartan does whatever they hold (their deaths, their lean, their ragdoll). */
export type ClipsFile = WeaponClass | 'shared';
/** What a clips file says of one clip, where it does. */
interface ClipExtras { layer?: string, speed?: number, aims?: [number, number][], ragdoll?: number, drops?: number }
/** The weapon classes, in the order their clips stand in for a class whose own have not come: the hammer's first. */
const weaponClasses: readonly WeaponClass[] = ['hammer', 'sword', 'ball'];
/** The game's name for the bone a Spartan holds things by (its right palm). */
const gripBone = 'b_r_grip';

/** A bone the scene moves, with how the model's stance holds it. */
interface Joint { bone: Object3D, parent: Object3D, rest: Quaternion }
/** The bones of a Spartan that its gait moves. */
interface Rig { model: Object3D, leftThigh: Joint, leftKnee: Joint, rightThigh: Joint, rightKnee: Joint, spine: Joint }
/** The sun's shadow cascades, their maps kept between frames (null where the renderer cannot), the materials set up to take them, and the sun they stand in for. */
interface Cascades { csm: CSM, kept: KeptShadows | null, ready: WeakSet<Material>, sun: InstanceType<Three['DirectionalLight']> }
/** The game's names for them. */
const rigBones = { leftThigh: 'b_l_thigh', leftKnee: 'b_l_calf', rightThigh: 'b_r_thigh', rightKnee: 'b_r_calf', spine: 'b_spine1' } as const;
type Vector3 = InstanceType<Three['Vector3']>;

/** Meters a foot: the film's positions are feet, the scene's meters (a Spartan's model is in meters). */
export const metersPerFoot = 0.3048;
/** How far above and below the plain floor the real court's floor is looked for, in meters, and from how high. */
const floorWithin = 2;
const floorSearch = 60;
/** How much higher a player's ring lies over the real court's floor than over the plain one, to clear it. */
const ringLift = 0.05;
/** Pieces of the real court wholly further than this from the court's middle (meters) never stand in the way of the view. */
const farFrom = 150;
/** A part of the real court whose top is this far (meters) above the floor stands in the way of a camera outside it. */
const standsFrom = 0.6;
/** How far above their feet a player is looked at, to tell what stands in the way. */
const chestHeight = 1.2;

/**
 * How the camera is held: turned about the court, looking straight down, flown freely, turned about a player, behind
 * a player looking the way they aim (third person), at their eyes (first person), or on their head: behind the helmet, or in its visor.
 */
export type CameraMode = 'orbit' | 'top' | 'free' | 'follow' | 'third' | 'first' | 'helmet' | 'visor';
/** Where the names are kept, drawn over the antialiased picture by themselves: no camera looks at this layer. */
const TAG_LAYER = 31;
/** The modes that put the camera where a player is, turned as they aim: the visitor does not move it. */
const rides = (mode: CameraMode) => mode === 'third' || within(mode);
/** Those on the player themselves, as wide across as the game's view: the map's walls are part of what they see. */
const within = (mode: CameraMode) => mode === 'first' || worn(mode);
/** Those that hang from the player's head (replayHelmet.ts). */
const worn = (mode: CameraMode): mode is 'helmet' | 'visor' => mode === 'helmet' || mode === 'visor';

/** How wide the view is, in degrees from top to bottom (through a player's eyes, as wide across as the game has it: eyeFieldOfView). */
const viewAngle = 45;
/** How far the free camera is from the eyes it set out from, in meters, before that player is seen again. */
const CLEAR_OF_HEAD = 1.2;
/** How quickly the third-person camera catches up with where it should be: the share of the way left, a second (as a rate). */
const chaseCatchUp = 10;
/** How far down (radians) that camera looks over a body on the floor. */
const overBody = -0.6;
/** How far a Spartan's outline in its team's color stands off its armor and what it holds, in meters. */
const outlineWidth = 0.022;
/** How far behind itself (meters) the outline is taken to be where depths are compared: farther than armor plates and a hammer's ribs stand off what is behind them, so it shows round the whole and not over them. CHOSEN by eye between 0.06 and 0.15. */
const outlineBehind = 0.15;
/** From this far off (meters) the outline widens a little with the distance, up to so many times: more made a far-off Spartan a blob. */
const outlineNear = 20;
const outlineWidest = 2;
/** How long after the last Spartan came they are put together in a few drawings (replayCrowd.ts). */
const CROWD_AFTER_MS = 1500;
/** How many shaders the graphics card is asked for at a time while the picture goes on: it waits for those it is at. Those of a court in another's place are asked for all at once, the picture stands then. */
const FEW_SHADERS = 2;
/** How long (milliseconds) the page works on the full court between two frames of the plain one: the longer, the sooner it is there. */
const COURT_SLICE = 30;
/** Goes on once a frame has been drawn and shown, or after a second where none is (a hidden tab; the page can be busy for longer than a frame takes). */
const aFrame = () => new Promise<void>(go => {
  requestAnimationFrame(() => { setTimeout(go); });
  setTimeout(go, 1000);
});
/** Shown this much farther on (or back) at once, the film was sought through, not played. */
const SEEK_SECONDS = 1;
/** The court's own cubemaps are drawn anew so many frames after its light was last changed: not all along while a slider is dragged. */
const RELIT_AFTER_FRAMES = 20;
/** Slower than this (feet a second) legs that are only swung take no steps one would hear. */
const STEPS_FROM = 0.5;
/**
 * The sun's shadow map: its texels a side, and how far from the court's middle it reaches, in court spans: far enough
 * that the map's tall pieces round the court (its towers, which shade half the floor in the game's pictures) are in it.
 */
export const SHADOW_MAP_SIZE = 2048;
/**
 * The sun's shadows in cascades over the view, as the game's cascaded shadow maps: so many maps, each farther and
 * coarser, sharp near the camera, out to this many court spans from it (the map's towers and cliffs round the court).
 */
export const SHADOW_CASCADES = 4;
/** How far a phone's one shadow map reaches from the court's middle, in court spans. */
export const PHONE_SHADOW_SPANS = 3;
/** The cascades' name in a lit material's program cache key (joinShader: a program is shared only by materials patched alike). */
export const CASCADES_PATCH = 'cascades';
export const SHADOW_FAR_SPANS = 15;
/** How far out the sun's shadow cameras stand, in court spans: what stands that far on the sun's side still shades the view. */
export const SHADOW_SUN_SPANS = 22;
/**
 * The court lit in the game's own units, behind the game's sky and through its display at the game's exposure
 * (gameDisplay.ts's GAME_EXPOSURE_EV, the whole frame). Exact: the game's shaders have no 1 / pi in their diffuse light
 * (its sun, its lights and its sky light alike), three.js's Lambert has, so a game light value is a three.js light of
 * pi times it. The sun is the map's (gameSky.ts's sunLight), the sky's light gameAmbient.ts's.
 */
export const GAME_LIGHT_SCALE = Math.PI;
/**
 * INFERRED: the level's sky (gameSky.ts's asLevelSky: the sky before the map's own, brighter settings) reflected in the
 * court's shiny pieces, at its own radiance (the game reflects its surroundings from probes this map's file does not
 * carry). MEASURED: the court's metal walls, which show nothing but what they mirror, come to 0.5 to 0.9 of the game's
 * own pictures of them with it (gameReflections.ts).
 */
export const GAME_SKY_REFLECTION = 1;
/** Exact: the light bridges' color is the game's own, before the camera's exposure, as the rest of the frame. */
export const GAME_HARD_LIGHT = 1;
/** A Spartan in more pieces than this is tinted in its team's color instead: an outline doubles what is drawn. */
const outlinePieces = 40;
const tintStrength = 0.3;

/** A stand-in figure's height and half its width, in meters: about a Spartan's. */
const figureHeight = 2.1;
const figureRadius = 0.36;
/** The stand-in ball's radius, the real ball's size across (the game's ball is about 0.30 m), and how high and how far ahead a carrier holds it, in meters. */
const ballRadius = 0.24;
const ballDiameter = 0.3;
/** Exact (the map's file): how far over its stand's middle a map places the ball's, in meters; and OURS: a ball this near the stand lies on it. */
const ballOnStand = 0.195;
const standReach = 0.6;
const carryHeight = 1.25;
const carryAhead = 0.45;
/** Where the camera is put from whoever it starts to follow, in meters (up, and back toward the viewer): nearer a Spartan, to see its armor. */
const followFigure = [6, 11] as const;
const followSpartan = [3.2, 6.5] as const;
/**
 * A Spartan's textures are kept at most this large a side. On a desktop with room, the light model's whole atlas (2048,
 * up to 512 px an armor piece): eight of them take about 680 MB of graphics memory (their decoded copies are let go of
 * once uploaded). One that says it has under ROOMY_GB of memory, or whose GPU takes no picture over 2048, keeps
 * spartanTextureOnSmallDesktop. A phone shares its little graphics memory with eight of them.
 */
const spartanTexture = 2048;
const spartanTextureOnSmallDesktop = 1024;
/** The memory a desktop says it has (navigator.deviceMemory, GB; Chrome only, and at most 8) to keep the whole atlas. */
const ROOMY_GB = 8;
/** The memory a phone says it has, at least, to light the court as the game does (gameLit). */
const GAME_LIGHT_GB = 3;
/**
 * The largest side of a picture of the real court, in pixels: on a desktop, all the render service bakes (1024 for what
 * stands near the court); on a phone, 256.
 */
const courtTexture = 1024;
const courtTextureOnPhone = 256;
const spartanTextureOnPhone = 128;
/**
 * The first-person arms' atlas on a phone, at most this large a side: what the arms took before they were baked sharper
 * for a desktop (up to 4096), so a phone's graphics memory holds what it did.
 */
const armsTextureOnPhone = 2048;

/**
 * A film position (feet; x and y the ground, z up) as a scene position (meters; y up, the film's +y into the screen).
 * One under the floor is stood on it, unless it may be `sunk`: the plain court has no pit to be in, the real one does.
 */
export function toScene(replay: Replay, x: number, y: number, z: number | null, sunk = false): [number, number, number] {
  const up = ((z ?? replay.floor) - replay.floor) * metersPerFoot;
  return [x * metersPerFoot, sunk ? up : Math.max(0, up), -y * metersPerFoot];
}

/** A number of a film's own, the same each time it is watched: another film has other birds. */
const filmSeed = (replay: Replay): number => Math.trunc(hash(replay.start, replay.end, replay.kills.length, replay.carries.length) * 2 ** 31);

/** Where a ball nobody has is; one without a height lies where it is, on the floor or its stand. */
export type LoosePlace = { x: number, y: number } & Partial<BallPlace>;

/** A match's court in 3D with its players and ball, moved to a moment at a time. */
export interface ReplayScene {
  /** Puts everyone alive where they are, the bodies of those who died lately as they fall and lie, and the ball where it lies when nobody has it. `tick` is the moment's own (told by the living when left out). */
  show(moments: readonly PlayerMoment[], looseBall: LoosePlace | null, tick?: number): void;
  /** Shows each team's score of the moment (the first team's first) on the real court's own scoreboard, where its file has one. */
  score(scores: readonly number[]): void;
  /** Holds the camera this way; `player` is who it stays on when following (null: nobody, so it only turns). */
  look(mode: CameraMode, player: number | null): void;
  /** Takes the free camera's flight: where it is turned to and goes, asked for with each frame while the camera is the free one. */
  flight(flight: ReplayFlight): void;
  /** The camera as it is: where, and what it looks at. */
  shot(): CameraShot;
  /** Has the camera at a shot, whoever would move it, until the next; null lets go of it where it is, the free camera's to fly on. */
  film(shot: CameraShot | null): void;
  /** How many times the feet of a player shown now have come down this life, as their legs are drawn; null while they stand, fly or are not there. */
  steps(player: number): number | null;
  /** Where the body of a player who died lately has come down to the floor, in the scene's meters; null while it still falls, and for the living. */
  down(player: number): readonly [number, number, number] | null;
  /** Draws on while its canvas is off the screen, or not: it is being recorded. */
  drawUnseen(on: boolean): void;
  /** Tells `drawn` of each picture as it stands on the canvas, from where it can be copied then and no later; null for nobody. */
  onDrawn(drawn: (() => void) | null): void;
  /** Stands the player's own Spartan model in for their figure. False when it could not be shown. */
  spartan(player: number, url: string): Promise<boolean>;
  /**
   * Takes the game's own clips for a weapon class (one file for every Spartan): from then on the Spartans stand, run,
   * jump, thrust and swing as the game has them, in place of the swung legs. False when the file could not be read.
   */
  animations(weapon: ClipsFile, url: string): Promise<boolean>;
  /**
   * Takes a player's own first-person arms (their render's `fp-arms`): from then on, looked through with the first-person
   * camera, they are drawn holding what the film says, posed by the game's first-person clips. Kept for when the camera
   * comes back to them. False when the file could not be read (the camera is at their eyes, nothing drawn).
   */
  arms(player: number, url: string): Promise<boolean>;
  /** Takes the game's first-person clips for a weapon class (one file for every player's arms). False when the file could not be read. */
  firstPersonAnimations(weapon: WeaponClass, url: string): Promise<boolean>;
  /**
   * Stands the game's own ball model in for the gold sphere, carried and lying: the model's node `ball`, sized to the real ball.
   * False when it could not be shown (the sphere stays).
   */
  ballModel(url: string): Promise<boolean>;
  /** Gives the Spartans that come from now on the game's Thruster on their backs. False when the file could not be read. */
  thruster(url: string): Promise<boolean>;
  /** Stands the map's real court (its 3D model) in for the plain floor. False when it could not be shown. `arrived` is called once its file is here, which leaves the line to others. */
  court(url: string, arrived?: () => void): Promise<boolean>;
  /** Puts the plain court back, letting go of the real one (and of one still on its way): what the visitor chose, not a fallback. */
  plainCourt(): void;
  /** Shows or hides the outlines (tints) in the teams' colors on every Spartan, those that come later too. */
  outlines(on: boolean): void;
  /** Whether the players have their name over them and their ring on the floor, from the next moment shown on. */
  names(on: boolean): void;
  /** Leaves the map's real court out of the picture, or brings it back: the players stand where they are, lit and shaded as on it. */
  hideMap(on: boolean): void;
  /** Lights the real court by the visitor's own light in place of the game's (null: the game's again), the ones that come later too. */
  light(light: OwnLight | null): void;
  /** Where a player's handles for posing them are on the canvas (0 to 1 across and down); none for one who is down, or without their Spartan. */
  handles(player: number): { handle: PoseHandle, x: number, y: number }[];
  /** Drags a handle so many of the canvas's pixels across and down, as the film stands: that is their pose there from now on. `turns` turns a hand or a foot where it is. */
  bend(player: number, handle: PoseHandle, across: number, down: number, turns: boolean): void;
  /** Whether a player was posed at the moment shown. */
  posed(player: number): boolean;
  /** Gives a player back the film's pose at the moment shown; without one, everybody all of theirs. */
  unpose(player?: number): void;
  dispose(): void;
}

/** What makeShaders is to make besides the shaders of what is under a root, and whether nobody waits for them any more. */
interface ToMake { pictures?: Promise<unknown>, passes?: readonly Pass[], jobs?: readonly (() => void)[], gone?: () => boolean, few?: number, slice?: number }

/** Makes the scene; `lost` is called if the browser takes the canvas's WebGL away (out of GPU memory, say). */
export type ReplaySceneFactory = (canvas: HTMLCanvasElement, replay: Replay, court: ReplayCourt | null, colors: HudColors, lost: () => void) => Promise<ReplayScene>;

/**
 * three.js is loaded here, on first use, so only a replay watched in 3D pays for it. Drawn with WebGL unless other
 * graphics are given (a test's stand-in).
 */
export const createReplayScene = async (
  canvas: HTMLCanvasElement,
  replay: Replay,
  court: ReplayCourt | null,
  colors: HudColors,
  lost: () => void,
  log: Pick<AppLog, 'warn' | 'info'>,
  graphics: SceneGraphicsFactory = (three, canvas) => webglGraphics(three, canvas, !onPhone()),
): Promise<ReplayScene> => {
  const [THREE, { GLTFLoader }, { OrbitControls }, { MeshoptDecoder }, { CSM }] = await Promise.all([
    import('three'),
    import('three/examples/jsm/loaders/GLTFLoader.js'),
    import('three/examples/jsm/controls/OrbitControls.js'),
    import('three/examples/jsm/libs/meshopt_decoder.module.js'),
    import('three/examples/jsm/csm/CSM.js'),
  ]);

  const drawing = await graphics(THREE, canvas);
  const { renderer } = drawing;
  const scene = new THREE.Scene();
  scene.environment = drawing.environment;
  // Everything is put in its place once a frame (frame), not again for each of the frame's drawings
  scene.matrixWorldAutoUpdate = false;
  const view = frameView(THREE, scene);
  const hemisphere = new THREE.HemisphereLight(HEMISPHERE_SKY, HEMISPHERE_GROUND, HEMISPHERE_INTENSITY);
  scene.add(hemisphere);
  /** The sky behind the real court, when its file gives one (freed with the scene, or when another court replaces it). */
  let sky: { dispose(): void } | null = null;
  /** The game's atmospheric fog on lit materials, with the game's sky (null without it): its uniforms and the materials it is on. */
  let fogging: { uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material> } | null = null;
  /** The game's sky light on lit materials, with the game's sky (null without it): its uniforms and the materials it is on. */
  let skyLit: { uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material> } | null = null;
  /** The game's reflections at a grazing angle on lit materials, with the game's sky (null without it): its uniform and the materials it is on. */
  let grazing: { uniforms: Record<string, { value: unknown }>, ready: WeakSet<Material> } | null = null;
  /** The game's diffuse light from its sun and lights on lit materials, with the game's sky (null without it, or where three.js's shader is not the one known). */
  let diffusing: { uniforms: ReturnType<typeof gameDiffuseUniforms>, ready: WeakSet<Material> } | null = null;
  /**
   * The map's reflection volume, with the game's sky when the court's file carries one (null without): what its
   * cubemap is drawn of (the court and the sky), how many frames the court has been drawn, the cubemap once it is, and
   * the materials that mirror it. `baked`: a court with the map's light probes mirrors as the game's baked maps do
   * (gameBakedMirrors.ts), a cubemap drawn over the map with the volume's; its map may have no volume.
   */
  let mirrored: { volume: GameReflectionVolume | null, court: Object3D, sky: Object3D, frames: number, drawn: boolean, drawing?: Iterator<unknown>, made: Surroundings[], uniforms: GameVolumeUniforms, baked: GameBakedUniforms | null, ready: WeakSet<Material> } | null = null;
  /** The sun's shadow cascades over the view, with the game's sky (null without it). */
  let cascades: Cascades | null = null;
  /** The visitor's own light, null for the game's; and what puts it on the court there is, with the game's sky (null without it). */
  let ownLight: OwnLight | null = null, lighting: LightSwitch | null = null;
  /** Whether the map is left out of the picture. */
  let mapHidden = false;
  /** The game's display transform the frame is drawn through, with the game's sky (null: three.js's own). */
  let display: GameDisplayPass | null = null;
  /** The game's contact shading, with the game's sky (null without it). */
  let occlusion: GameAo | null = null;
  /** Whether a court's light probes are still being unpacked: what its cubemaps are lit by. */
  let unpacking = false;
  /** What the court's own cubemaps are blurred with, whose shader is made with the court's. */
  const filter = cubeFilter(THREE);
  /** The court's depth, drawn before the court is lit, with the game's sky (null without it). */
  let first: DepthFirst | null = null;
  /** The copies of the real court's far pieces, of which only those in the view are drawn (null without a real court). */
  let copies: FarCopies | null = null;
  /** The real court's plain pieces in batches (null without any). */
  let batched: Batches | null = null;
  /** The real court once it is in its place, where it stays. */
  let stillCourt: Object3D | null = null;
  /** What is still coming with a court that its shaders depend on: the map's light probes, the light of the level's cubemap. */
  let coming: Promise<void>[] = [];
  /** The court (its turn) whose shaders are being made: the plain one plays on meanwhile; where another stood before, its last picture stands. */
  let making: number | null = null;
  /** While a court is made in the plain one's place: the scene as the plain one has it. Null at any other time, and where another court stood before. */
  let before: AsItWas | null = null;
  /** How many models' shaders and pictures are being made ready: the graphics card is busy with them. */
  let preparing = 0;
  /** Whoever sends the graphics card something large, or has shaders made, waits for a turn. */
  const atCard = cardTurns();
  /** How many files of it are coming, their parts being built. */
  let loading = 0;
  /** The shaders whose final code is made. */
  const drawnWith = new WeakSet<object>();
  /** A court with its water as the game's shader draws it (gameWater.ts): its contact shading, then its frame. Null without. */
  /** What joined the court's materials as it was lit is told that a copy of one has it already. Null without the game's look. */
  let asJoined: ((copy: Material) => void) | null = null;
  let water: { waters: ReadonlySet<Object3D>, shade: (take?: () => void) => void, shadeFace: (from: InstanceType<Three['PerspectiveCamera']>, side: number) => void, draw: () => void } | null = null;
  /** The game's temporal antialiasing, with the game's display where the renderer can keep its pictures. Null: four samples a pixel. */
  let temporal: GameTemporal | null = null;
  /** Where the court's effects lie on the picture, for it. */
  let effectMask: GameEffectMask | null = null;

  const { minX, minY, maxX, maxY } = replay.bounds;
  const [left, , near] = toScene(replay, minX, minY, null);
  const [right, , far] = toScene(replay, maxX, maxY, null);
  const center = new THREE.Vector3((left + right) / 2, 0, (near + far) / 2);
  const length = right - left;
  const depth = near - far;
  const span = Math.max(length, depth);

  const camera = new THREE.PerspectiveCamera(45, 1, 0.2, span * 8);
  const reversed = (renderer as { capabilities?: { reversedDepthBuffer?: boolean } }).capabilities?.reversedDepthBuffer === true;
  reverseDepth(camera, reversed);
  const controls = new OrbitControls(camera, canvas);
  controls.enableDamping = true;
  controls.target.copy(center);
  // Never under the floor, never so far that the court is a dot
  controls.maxPolarAngle = Math.PI / 2 - 0.03;
  controls.minDistance = 2;
  controls.maxDistance = span * 2.5;
  const fromTheSide = () => camera.position.set(center.x, span * 0.42, center.z + span * 0.62);
  fromTheSide();

  // What the scene made itself, to free when it goes
  const owned: { dispose(): void }[] = [];
  const keep = <T extends { dispose(): void }>(thing: T): T => {
    owned.push(thing);
    return thing;
  };
  /** The pictures the Spartans' coatings are painted with, each once for all of them. */
  const coatings = sharedPictures(THREE, drawing.renderer, undefined, atCard);
  if (coatings) keep(coatings);
  const flat = (color: string, opacity = 1) => keep(new THREE.MeshStandardMaterial({ color, roughness: 0.9, metalness: 0, transparent: opacity < 1, opacity }));

  /** What moves casts the sun's shadow, but on a phone, whose one map is drawn once: the shadow would stay where it was. */
  const castsMoving = (part: Object3D) => {
    if (!onPhone()) castMoving(part);
  };

  /**
   * Whether a court is drawn in the game's light: its file carries the game's display, and a phone can carry it (its
   * sky's tables are 32-bit floats, and take a floor of memory; one that cannot say its memory, an iPhone, is taken to
   * have it). The others keep to the court's own colors under this viewer's lights.
   */
  const gameLit = (environment: unknown): boolean => {
    if (readGameDisplay(environment) === null) return false;
    if (!onPhone()) return true;
    const { extensions } = drawing.renderer as unknown as DisplayRenderer, memory = (navigator as { deviceMemory?: number }).deviceMemory;
    return extensions?.has('EXT_color_buffer_float') === true && drawing.gpu.maxTextureSize >= SHADOW_MAP_SIZE && (memory === undefined || memory >= GAME_LIGHT_GB);
  };

  /** The real court's pictures as this device draws them. */
  const courtPictures = async (gltf: GLTF, later: (pictures: Promise<void>) => void) => {
    // A whole map has a couple of hundred pictures: at the size they come in they are hundreds of megabytes of
    // graphics memory, more than a phone has
    await shrinkTextures(THREE, gltf.scene, onPhone() ? courtTextureOnPhone : courtTexture, log);
    // A piece scaled more along one axis than another is lit as the game lights it
    withGameNormals(gltf.scene, onPhone() ? coatedMaterials(gltf.scene) : undefined);
    // The file's glow is in the game's units (gameGlow.ts): drawn so through the game's display alone, else held to
    // its own colors, before the coatings read their zones
    const throughGame = gameLit(gltf.scene.userData['environment']);
    if (!throughGame) holdCourtGlow(gltf.scene);
    // A desktop draws the floor and walls near the court as the game does (their Forge blocks' coatings): the floor's
    // tiles, which its baked picture is far too small to hold. A phone keeps to the bake
    const texture = (i: number) => gltf.parser.getDependency('texture', i);
    if (!onPhone()) await applyInfiniteCoatings(THREE, gltf.scene, texture, log, drawing.anisotropy, later);
    // The light bridges' panels as the game draws them: their frame, glyphs, circuits and moving energy. Through the
    // game's display transform they take the game's camera exposure, as the game's shader does. A phone in the plain
    // look keeps their flat color
    if (!onPhone() || throughGame) await applyHardLights(THREE, gltf.scene, texture, log, undefined, throughGame ? GAME_HARD_LIGHT : undefined, throughGame ? 2 ** GAME_EXPOSURE_EV : undefined);
    // The rocks' three layers laid per pixel over each rock's own normals, as the game lays them: the grain of a
    // rock face, which a baked picture (a texel every meter or two of a cliff) cannot hold
    if (!onPhone()) await applyGameRocks(THREE, gltf.scene, texture, log, drawing.anisotropy);
    // The mottles of the glass panes inside them
    await applyGamePanes(THREE, gltf.scene, texture, log, drawing.anisotropy);
    // Their light behind the glass panes inside them, as the game orders what is see-through
    (drawing.renderer as unknown as { setTransparentSort?: (order: ReturnType<typeof hardLightSort>) => void }).setTransparentSort?.(hardLightSort(camera));
  };

  /** What the swords' blades are drawn into now: they flow on the page's clock, as the court's effects do. */
  const blades = (): BladeView => ({ seconds: performance.now() / 1000, exposure: display?.exposed.value ?? null });

  // Through a player's eyes, their own arms, drawn over the court and lit as it is (its sky's light and its sun)
  const firstPerson = createFirstPersonArms(THREE, async url => {
    const gltf = await loadModel(url);
    // A phone keeps the baked pictures, small; a desktop draws the armor's coating as the game does
    if (onPhone()) await shrinkTextures(THREE, gltf.scene, armsTextureOnPhone, log);
    else await applyInfiniteCoatings(THREE, gltf.scene, i => gltf.parser.getDependency('texture', i), log, drawing.anisotropy);
    return gltf;
  }, log, blades, arms => atCard(() => makeArmsShaders(arms)));
  firstPerson.scene.environment = scene.environment;
  const armsSky = new THREE.HemisphereLight(HEMISPHERE_SKY, HEMISPHERE_GROUND, HEMISPHERE_INTENSITY);
  const armsSun = new THREE.DirectionalLight(0xffffff, 0);
  firstPerson.scene.add(armsSky, armsSun, armsSun.target);
  /** The real court's sun, when it has one. */
  let courtSun: InstanceType<Three['DirectionalLight']> | null = null;
  /** How the watched player's arms are posed now; null when none are drawn (another camera, empty hands, nobody alive). */
  let firstPersonPose: FirstPersonPose | null = null;
  /** The arms' lights as the court's are now. */
  const lightArms = () => {
    armsSky.color.copy(hemisphere.color);
    armsSky.groundColor.copy(hemisphere.groundColor);
    armsSky.intensity = hemisphere.intensity;
    firstPerson.scene.environment = scene.environment;
    firstPerson.scene.environmentIntensity = scene.environmentIntensity;
    armsSun.intensity = courtSun?.intensity ?? 0;
    if (!courtSun) return;
    armsSun.color.copy(courtSun.color);
    // A sun's light is all one way: from where it is toward what it shines on
    courtSun.getWorldPosition(armsSun.position).sub(courtSun.target.getWorldPosition(armsSun.target.position));
    armsSun.target.position.set(0, 0, 0);
  };

  // The floor, the line between the halves, the center circle and each team's end
  const floor = new THREE.Mesh(keep(new THREE.PlaneGeometry(length, depth)), flat(colors.surface));
  floor.rotation.x = -Math.PI / 2;
  floor.position.copy(center);
  // The plain court: what is drawn until (or without) the map's real one
  const plain = new THREE.Group();
  plain.name = 'plain-court';
  scene.add(plain);
  plain.add(floor);
  const marks = keep(new THREE.LineBasicMaterial({ color: colors.border }));
  const outline = [
    left, near, right, near, right, near, right, far, right, far, left, far, left, far, left, near,
    center.x, near, center.x, far,
  ];
  const lines: number[] = [];
  for (let i = 0; i < outline.length; i += 2) lines.push(outline[i], 0.02, outline[i + 1]);
  const circle = 14 * metersPerFoot;
  for (let i = 0; i < 48; i++) {
    const [a, b] = [(i / 48) * 2 * Math.PI, ((i + 1) / 48) * 2 * Math.PI];
    lines.push(center.x + circle * Math.cos(a), 0.02, center.z + circle * Math.sin(a), center.x + circle * Math.cos(b), 0.02, center.z + circle * Math.sin(b));
  }
  const lineGeometry = keep(new THREE.BufferGeometry());
  lineGeometry.setAttribute('position', new THREE.Float32BufferAttribute(lines, 3));
  plain.add(new THREE.LineSegments(lineGeometry, marks));
  if (replay.lowEnd !== null) {
    const band = 6 * metersPerFoot;
    for (const [team, x] of [[replay.lowEnd, left + band / 2], [1 - replay.lowEnd, right - band / 2]] as const) {
      const end = new THREE.Mesh(keep(new THREE.PlaneGeometry(band, depth)), flat(teamColor(colors, team), 0.35));
      end.rotation.x = -Math.PI / 2;
      end.position.set(x, 0.01, center.z);
      plain.add(end);
    }
  }

  // What lies flat just over the floor, with the height it has over the plain one: lifted onto the real court's floor
  // when that is shown (it is not at the plain floor's height to the centimeter)
  const lying: { part: Object3D, over: number, atFeet: boolean }[] = [];
  // The court's own marks, when its map was read: each team's goal as a plate in its color, and where the ball starts
  for (const goal of court?.goals ?? []) {
    const [x, , z] = toScene(replay, goal.x, goal.y, null);
    const plate = new THREE.Mesh(keep(new THREE.CircleGeometry(Math.max(goal.radius * metersPerFoot, 1), 40)), flat(teamColor(colors, goal.team), 0.75));
    plate.name = `goal-${goal.team}`;
    plate.rotation.x = -Math.PI / 2;
    plate.position.set(x, 0.05, z);
    lying.push({ part: plate, over: 0.05, atFeet: false });
    scene.add(plate);
  }
  if (court?.ball) {
    const [x, , z] = toScene(replay, court.ball.x, court.ball.y, null);
    const stand = new THREE.Mesh(keep(new THREE.RingGeometry(0.55, 0.75, 32)), flat(colors.gold, 0.8));
    stand.name = 'ball-stand';
    stand.rotation.x = -Math.PI / 2;
    stand.position.set(x, 0.05, z);
    lying.push({ part: stand, over: 0.05, atFeet: false });
    scene.add(stand);
  }

  // One group a player: a ring on the floor in the team's color, a figure (until their Spartan stands in), their name
  const body = keep(new THREE.CapsuleGeometry(figureRadius, figureHeight - 2 * figureRadius, 4, 12));
  // Wide enough to find from across the court: a Spartan is small on a field this size
  const ringShape = keep(new THREE.RingGeometry(1.0, 1.4, 40));
  const carrierShape = keep(new THREE.RingGeometry(1.6, 1.9, 40));
  const gold = keep(new THREE.MeshStandardMaterial({ color: colors.gold, emissive: colors.gold, emissiveIntensity: 0.4, roughness: 0.4 }));
  const visorShape = keep(new THREE.BoxGeometry(figureRadius * 0.7, 0.22, figureRadius * 1.3));
  const visorLook = flat(colors.heading);
  interface Actor {
    player: ReplayPlayer, group: Group, figure: Object3D, ring: Object3D, carrier: Object3D, tag: Object3D, model: Group | null, rig: Rig | null,
    /** The bones that are moved after the clips have posed them; null for a model without them. */
    body: BodyBones | null,
    /** Those that are posed by hand, and the cameras on its helmet (undefined until one is asked for); null for a model without. */
    posable: PosedBones | null, worn: ReturnType<typeof helmetCameras> | undefined,
    /** The model's mixer: its own stance's and what it holds'. The game's clips pose it without (replayPoser.ts), its bones in their order and the pose they were given last. */
    mixer: AnimationMixer | null, bones: (Object3D | null)[] | null, pose: Pose | null,
    /** The model's own stance, held until the game's clips take the body over. */
    stance: AnimationAction | null,
    /** The clip that shows each weapon (or none) in its hands, and the one now playing (with what it is for). */
    holds: Record<HeldClass, AnimationClip | null>, held: AnimationAction | null, holding: HeldClass | null, stowed: StowedWeapons | null,
    /** The weapon nodes a light model made to the render service's contract carries (none: an older render, held by the clips above). */
    weapons: Object3D[],
    /** Its outlines, to show or hide. */
    glow: Glow | null,
    /** The bone it holds things by, when its model has it. */
    grip: Object3D | null,
    /** How far up they aim now, when the film says; their team's color. */
    pitch: number | null, color: string,
  }
  const actors = new Map<number, Actor>();
  for (const player of replay.players) {
    const color = teamColor(colors, player.team);
    const group = new THREE.Group();
    group.name = `player-${player.id}`;
    const figure = new THREE.Mesh(body, flat(color));
    figure.name = 'figure';
    figure.position.y = figureHeight / 2;
    const ring = new THREE.Mesh(ringShape, flat(color));
    ring.rotation.x = -Math.PI / 2;
    ring.position.y = 0.03;
    const carrier = new THREE.Mesh(carrierShape, gold);
    carrier.rotation.x = -Math.PI / 2;
    carrier.position.y = 0.04;
    lying.push({ part: ring, over: 0.03, atFeet: true }, { part: carrier, over: 0.04, atFeet: true });
    carrier.name = 'carrier';
    carrier.visible = false;
    // A visor on the figure's front (+x), so the way it faces shows
    const visor = new THREE.Mesh(visorShape, visorLook);
    visor.position.set(figureRadius * 0.75, figureHeight * 0.82, 0);
    figure.add(visor);
    castsMoving(figure);
    visor.position.y -= figureHeight / 2;
    const tag = nameTag(THREE, player.name, color, colors, keep);
    group.add(figure, ring, carrier, tag);
    group.visible = false;
    scene.add(group);
    actors.set(player.id, { player, group, figure, ring, carrier, tag, model: null, rig: null, body: null, posable: null, worn: undefined, mixer: null, bones: null, pose: null, stance: null, holds: { hammer: null, sword: null, none: null }, held: null, holding: null, stowed: null, weapons: [], glow: null, grip: null, pitch: null, color });
  }
  // The ball: a gold sphere until the game's own model comes (or when it cannot), which takes its place in the same group
  const ball = new THREE.Group();
  ball.name = 'ball';
  ball.visible = false;
  const sphere = new THREE.Mesh(keep(new THREE.SphereGeometry(ballRadius, 20, 12)), gold);
  sphere.name = 'ball-sphere';
  ball.add(sphere);
  // The game's marks on it, once it is the game's
  const ballLook = ballMarks(THREE, () => (display ? display.exposed.value * DISPLAY_KEEPS : 1));
  ballLook.group.visible = false;
  keep(ballLook);
  ball.add(ballLook.group);
  scene.add(ball);
  castsMoving(ball);
  /** The game's ball model, centered and sized, once it has come; and how high the ball's middle is where it lies on the floor. */
  let ballModel: Group | null = null;
  /** The Thruster every Spartan wears; null in a match without, and until its file is here. */
  let thruster: Mesh | null = null, thrusterFile: Group | null = null;
  let ballRest = ballRadius;
  /** Where the real court's ball stand is, when it has one. */
  let ballStand: Vector3 | null = null;

  /** Whoever asked for less motion sees nobody thrown. */
  const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  let mode: CameraMode = 'orbit';
  let followed: number | null = null;
  /** Who is alive at the moment shown. */
  let alive = new Set<number>();
  /** Who is on the court then: the living, and the dead whose bodies lie there. */
  let onCourt = new Set<number>();
  /** The riding camera goes straight to its place (not eased there) on its next frame. */
  let snap = true;
  /** Whether the players' names and rings are shown. */
  let named = true;
  /** Whether a clip has the camera: nobody else moves it. */
  let filmed = false;
  /** Who flies the free camera. */
  let flight: ReplayFlight | null = null;
  /** The player whose eyes the free camera set out from: not seen until it is clear of their head. */
  let leaving: number | null = null;
  let disposed = false;
  let seen = true;
  let drawn = performance.now();
  /** How large the court is drawn, of the canvas, where the display's last pass brings it to size; the names are drawn on the canvas itself. */
  const drawingScale = gameScale();
  const sized = renderer as unknown as Partial<DisplayRenderer> & { getContext?(): WebGL2RenderingContext };
  const card = cardTimer(sized.getContext?.(), ms => drawingScale.card(ms));
  const wholeSize = sized.getDrawingBufferSize?.bind(sized);
  if (wholeSize) {
    // Every picture the court is drawn through takes its size from this
    sized.getDrawingBufferSize = size => {
      wholeSize(size);
      return temporal && drawingScale.value < 1 ? size.multiplyScalar(drawingScale.value).round() : size;
    };
  }

  const resize = () => {
    const { clientWidth, clientHeight } = canvas;
    if (clientWidth === 0 || clientHeight === 0) return;
    renderer.setSize(clientWidth, clientHeight, false);
    // As fast as it was at the other size says nothing of this one
    drawingScale.pause();
    camera.aspect = clientWidth / clientHeight;
    camera.updateProjectionMatrix();
  };
  /** Moves the camera and what it looks at together: the view is kept, only its place changes. */
  const shift = (by: Vector3) => {
    camera.position.add(by);
    controls.target.add(by);
  };
  /** Whether a player is not to be seen: looked through, or the free camera has only just left their eyes. */
  const unseen = (player: number) => (mode === 'first' && followed === player) || (mode === 'free' && leaving === player);
  /** The free camera's frame: turned and moved as its flight says, above the floor. */
  const fly = (seconds: number) => {
    if (!flight) return;
    const { turn, tilt, by } = flight.step(seconds);
    camera.rotation.set(tilt, turn, 0, 'YXZ');
    shift(new THREE.Vector3(...by));
    if (camera.position.y < 0.5) camera.position.y = 0.5;
    leave();
  };
  /** The player whose eyes the camera set out from is seen again once it is clear of their head. */
  const leave = () => {
    if (leaving === null) return;
    const from = actors.get(leaving)?.group;
    if (from && Math.hypot(from.position.x - camera.position.x, from.position.y + eyeHeight - camera.position.y, from.position.z - camera.position.z) < CLEAR_OF_HEAD) return;
    if (from) from.visible = onCourt.has(leaving);
    leaving = null;
  };
  // The real court's parts that stand above its floor (walls, goals, a roof), each with the box it fills
  let standing: { box: Box3, hidden: boolean, hide: (hidden: boolean) => void }[] = [];
  const hiddenMask = 1 << HIDDEN_LAYER;
  const sight = new THREE.Ray();
  const met = new THREE.Vector3();
  const toward = new THREE.Vector3();
  /** Shows the camera all that was hidden to clear its view. */
  const showStanding = () => {
    for (const piece of standing) {
      if (!piece.hidden) continue;
      piece.hidden = false;
      piece.hide(false);
    }
  };
  /**
   * Hides what stands between the camera and anyone on the court (or what it looks at), as a wall seen from outside does.
   * From the camera alone (HIDDEN_LAYER): it stands in the game, so its shadow stays on the court.
   */
  const clearView = () => {
    if (standing.length === 0) return;
    showStanding();
    // Flown freely or through a player's eyes the camera is in the map: its walls are part of the view
    if (mapHidden || mode === 'free' || within(mode)) return;
    const looked = [controls.target, ...[...actors.values()].filter(a => a.group.visible).map(a => a.group.position)];
    for (const point of looked) {
      toward.set(point.x, point.y + chestHeight, point.z).sub(camera.position);
      // A camera on the very spot it looks at sees nothing in the way
      const distance = Math.max(toward.length(), 1e-6);
      sight.set(camera.position, toward.divideScalar(distance));
      for (const piece of standing) {
        if (piece.hidden || !sight.intersectBox(piece.box, met) || met.distanceTo(camera.position) >= distance) continue;
        piece.hidden = true;
        piece.hide(true);
      }
    }
  };
  const aim = new THREE.Vector3();
  const place = new THREE.Vector3();
  /** Puts the camera where one on a player's head is. False for a player without their Spartan. */
  const wear = (actor: Actor, which: 'helmet' | 'visor'): boolean => {
    if (!actor.model) return false;
    actor.worn ??= helmetCameras(THREE, actor.model);
    if (!actor.worn) return false;
    wearCamera(THREE, camera, actor.worn, which);
    controls.target.copy(camera.position).add(camera.getWorldDirection(aim));
    return true;
  };
  /** Puts the camera with the player it rides with, if they are alive: behind them, or at their eyes. */
  const ride = (seconds: number) => {
    // Through a player's eyes the view is as wide across as the game's, whatever the canvas's shape now
    if (within(mode)) {
      camera.fov = eyeFieldOfView(camera.aspect);
      camera.updateProjectionMatrix();
    }
    const actor = followed === null || !onCourt.has(followed) ? undefined : actors.get(followed);
    if (!actor) return;
    // Dead, whoever's eyes these were is watched from behind where their body lies
    const lies = alive.has(followed!) ? null : fallen.died(followed!);
    // Through their eyes with their own arms, the camera is the arms' eye bone
    if (mode === 'first' && !lies && firstPersonPose && firstPerson.pose(firstPersonPose, camera)) {
      controls.target.copy(camera.position).add(camera.getWorldDirection(aim));
      snap = false;
      return;
    }
    firstPerson.hide();
    if (worn(mode) && !lies && wear(actor, mode)) {
      snap = true;
      return;
    }
    const { x, y, z } = actor.group.position;
    const feet: Triple = [x, y, z];
    const looks = lies ? overBody : actor.pitch;
    // (a figure without a Spartan has its eyes for its visor)
    const eyes = (mode === 'first' || mode === 'visor') && !lies;
    const shot = eyes ? eyeShot(feet, actor.group.rotation.y, looks) : chaseShot(feet, actor.group.rotation.y, looks);
    // Eyes are where they are; a camera behind eases after them, so a quick turn is a swing, not a jump
    const share = snap || eyes ? 1 : 1 - Math.exp(-chaseCatchUp * seconds);
    snap = false;
    camera.position.lerp(place.set(...shot.position), share);
    controls.target.lerp(aim.set(...shot.target), share);
    camera.lookAt(controls.target);
  };
  let cascadeFrames = 0;
  /** What moves on the court and casts the sun's shadow now: whoever is seen, and the ball. */
  const movers = (): Object3D[] => [...[...actors.values()].map(actor => actor.group), ball].filter(part => part.visible);
  /** What came into the scene since the court was lit takes what the court's pieces took: the sun's shadows, the fog, the sky's light and the game's reflections. */
  const joinNewcomers = (root: Object3D = scene) => {
    if (cascades) receiveCascades(cascades, root);
    if (fogging) withGameFog(root, fogging.uniforms, fogging.ready);
    if (skyLit) lightBySky(skyLit, root);
    if (grazing) withGameGrazing(root, grazing.uniforms, grazing.ready);
    if (mirrored) withGameReflectionVolume(THREE, root, mirrored.uniforms, mirrored.ready);
    if (diffusing) withGameDiffuse(root, diffusing.uniforms, diffusing.ready);
  };
  /**
   * The passes over the whole picture (contact shading, bloom, display) drawn once with nothing in them and out of
   * sight: their few shaders are made now, and not in a first frame that has the graphics card busy for a second or two.
   * Gives those that cannot be drawn with yet, for their shaders to be made with the court's.
   */
  const rehearse = (): Pass[] => {
    if (!canCompile(renderer)) return [];
    // A piece of each kind (alone, one of a set, moved by bones; of both sides or one), as small as can be: each has shaders of its own for its depth
    const kinds = standIns(THREE), nothing = new THREE.Scene().add(...kinds), unseen = new THREE.WebGLRenderTarget(1, 1), before = renderer.getRenderTarget();
    renderer.setRenderTarget(unseen);
    occlusion?.draw(nothing, camera);
    display?.begin();
    // A frame that has the contact shading's depth never draws the court's own first
    const own = sharedDepth() ? null : first;
    for (const kind of kinds) own?.add(kind);
    own?.draw(nothing, camera, () => undefined);
    for (const kind of kinds) own?.remove(kind);
    display?.seen();
    const smoothing = temporal;
    // What it holds over is dropped at the first frame: that one is of another size
    display?.end(smoothing ? graded => smoothing.resolve(graded, []) : undefined);
    // An empty picture is black: the camera would open up for it
    display?.meter?.restart();
    renderer.setRenderTarget(before);
    unseen.dispose();
    for (const { geometry, material } of kinds) {
      geometry.dispose();
      for (const one of [material].flat()) one.dispose();
    }
    // The sun's maps, for good: the first frame has none left to draw
    sunMaps();
    const target = display?.target ?? null;
    return [
      ...(effectMask ? [{ root: effectMask.scene, target }] : []),
      // The last pass is drawn on the canvas, by a shader for the canvas: made without drawing there
      ...(display ? [{ root: display.screen, target: null }] : []),
      // The court's own cubemaps are drawn once it shows (drawVolume)
      ...(mirrored ? [{ root: filter.box, target }] : []),
      // What is mirrored on the screen is looked for from the second frame on
      ...(occlusion?.mirrored ? [{ root: occlusion.mirrored, target }] : []),
    ];
  };
  /** Draws the view's list into a picture nobody sees, of the kind a frame is drawn into. */
  const drawUnseen = (seen: Object3D = view.scene) => {
    const drawer = drawing.renderer as unknown as DisplayRenderer & { shadowMap?: { autoUpdate: boolean } };
    const before = drawer.getRenderTarget(), shadows = drawer.shadowMap, updating = shadows?.autoUpdate ?? true;
    const unseen = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType });
    try {
      if (shadows) shadows.autoUpdate = false;
      drawer.setRenderTarget(unseen);
      drawer.render(seen, camera);
    } finally {
      if (shadows) shadows.autoUpdate = updating;
      drawer.setRenderTarget(before);
      unseen.dispose();
    }
  };
  /** Has the shaders of what is under `root` (the whole scene without one) made in the background, joined to all they are to be joined to. */
  const makeShaders = async (root: Object3D = view.scene, { pictures, passes, jobs, gone = () => disposed, few = FEW_SHADERS, slice }: ToMake = {}) => {
    joinNewcomers(root);
    occlusion?.join(root, water?.waters);
    display?.meter?.join(root);
    preparing++;
    try {
      await display?.meter?.settled();
      if (gone()) return;
      await compileAhead(renderer, root, camera, view.scene, display?.target ?? null, {
        draw: part => view.alone(part, camera, () => { drawUnseen(); }),
        gone, seen: drawnWith, passes, jobs, few, slice,
        later: pictures && { come: pictures, waits: material => (material as Material | undefined)?.userData['coated'] === true },
      });
    } finally {
      preparing--;
    }
  };
  /** The arms' scene as `view` is the court's: to draw one thing of it by itself. */
  const armsView = frameView(THREE, firstPerson.scene);
  /** The same for what is drawn with the watched player's arms, whose scene has lights of its own: other shaders, for the same materials too. */
  const makeArmsShaders = async (root: Object3D) => {
    lightArms();
    if (skyLit) withGameAmbient(THREE, root, skyLit.uniforms, skyLit.ready);
    preparing++;
    try {
      await display?.meter?.settled();
      await compileAhead(renderer, root, camera, firstPerson.scene, display?.target ?? null, {
        draw: part => armsView.alone(part, camera, () => { drawUnseen(armsView.scene); }),
        gone: () => disposed, seen: drawnWith, few: FEW_SHADERS,
      });
    } finally {
      preparing--;
    }
  };
  /**
   * Draws the scene into the display pass (or the canvas): the contact shading first, then the frame. A court with
   * water (gameWater.ts) is drawn in the water's two steps, and its contact shading's depth without the water: the
   * water reads what lies under it there.
   */
  const behind = behindUniforms(THREE);
  /**
   * The contact shading's depth as the frame's own, where the frame has one sample a pixel as that has (the antialiasing's):
   * no pixel hidden behind another is lit, and no piece's depth is drawn twice. The pieces beyond the camera's far plane
   * are not in it: their depth in the picture is their own, behind all else (gameFar.ts). Gives what takes it over.
   */
  const sharedDepth = (): (() => void) | undefined => {
    const shade = occlusion, target = display?.target;
    if (!temporal || !shade || !target?.depthTexture || !canShareDepth(renderer)) return undefined;
    return () => startWithDepth(renderer, shade.depth, target);
  };
  const drawCourt = () => {
    if (temporal) {
      const { x, y } = (renderer as unknown as DisplayRenderer).getDrawingBufferSize(drawingSize);
      temporal.aside(camera, x, y);
      effectMask?.resize(x, y);
    }
    const sharing = sharedDepth();
    // The frame's own picture must be there to take the depth
    if (sharing) display?.begin(scene, camera);
    if (water) water.shade(sharing);
    else occlusion?.draw(view.scene, camera, undefined, sharing);
    if (!sharing) display?.begin(scene, camera);
    const { width, height } = display?.target ?? drawingSize;
    lookBehind(behind, occlusion?.depth ?? null, width, height, camera);
    const lit = () => (water ? water.draw() : renderer.render(view.scene, camera));
    if (sharing && canShareDepth(renderer)) overDepth(renderer, lit);
    else if (first) first.draw(view.scene, camera, lit);
    else lit();
    // Before the arms, which clear the court's depth
    effectMask?.draw(camera);
  };
  /** Puts everything in its place. The real court stands still, 1,400 pieces of it: only what the look adds to it moves. */
  const placeAll = () => {
    for (const part of scene.children) {
      if (part.id !== stillCourt?.id) part.updateMatrixWorld();
      else for (const added of part.children) if (added.matrixAutoUpdate) added.updateMatrixWorld();
    }
  };
  const drawingSize = new THREE.Vector2();
  /** The names over the finished picture: sharp, and never part of what is held over. */
  const drawTags = () => {
    const clearing = renderer.autoClear;
    renderer.autoClear = false;
    for (const { group, tag } of actors.values()) {
      if (!group.visible || !tag.visible) continue;
      tag.layers.set(0);
      renderer.render(tag, camera);
      tag.layers.set(TAG_LAYER);
    }
    renderer.autoClear = clearing;
  };
  /** Everything in its place, and the sun's maps for the view as it is now: those drawn for the last frame's would not reach all of it. */
  const sunMaps = () => {
    camera.updateMatrixWorld();
    cascades?.csm.update();
    placeAll();
    // A segment of the scoreboard came or went
    if (batched?.batches.map(partsTurned).some(Boolean)) cascades?.kept?.changed();
    // The sun sees copies the camera does not
    const whole = () => { copies?.all(); };
    if (cascades?.kept) cascades.kept.draw(movers(), whole, crowd);
    else whole();
  };
  /** Whether a phone's one shadow map (shadeOnce) is still to be drawn: with the first frame of the court, when all of it stands. */
  let shadowDue = false;
  /** Has it drawn with this frame, of every piece: those out of the view, and those hidden to clear it. */
  const drawOnce = () => {
    shadowDue = false;
    showStanding();
    (renderer as unknown as { shadowMap: { needsUpdate: boolean } }).shadowMap.needsUpdate = true;
  };
  /** Remembers the plain court and all that is drawn with it, the watched player's arms too, for as long as the full one is made: what is done through it finds no other. */
  const plainAsItWas = (): AsItWas => {
    const { once, forGood } = asItWas(scene, hemisphere, plain, (drawing.renderer as { shadowMap?: { enabled: boolean, type: number } }).shadowMap, [firstPerson.scene]);
    return {
      once(work) {
        const full = { display, courtSun };
        display = courtSun = null;
        try {
          once(work);
        } finally {
          ({ display, courtSun } = full);
        }
      },
      forGood,
    };
  };
  /** The camera's frame, by who has it: a clip, a player it rides with, its flight, or the visitor's mouse. */
  const moveCamera = (seconds: number) => {
    if (filmed) leave();
    else if (rides(mode)) ride(seconds);
    else if (mode === 'free') fly(seconds);
    else controls.update();
  };
  /** A frame of the plain court while the full one is made: as it was, straight on the canvas. */
  const drawPlain = () => {
    const now = performance.now(), seconds = Math.min((now - drawn) / 1000, 0.1);
    drawn = now;
    moveCamera(seconds);
    view.next();
    crowd?.look();
    for (const child of scene.children) if (child.visible) child.updateMatrixWorld();
    const tags = [...actors.values()].map(({ tag }) => ({ tag, mask: tag.layers.mask }));
    for (const { tag } of tags) tag.layers.set(0);
    renderer.render(scene, camera);
    for (const { tag, mask } of tags) tag.layers.mask = mask;
    if (mode !== 'first') return;
    lightArms();
    firstPerson.draw(renderer, camera);
  };
  let kickedAt = -1, kicks = 0;
  /** Kicks the camera for this frame, as a goal's explosion does while the match plays (never for who asked for less motion). Gives what puts it back. */
  const kicked = (): (() => void) => {
    const still = kickedAt === shownAt;
    kickedAt = shownAt;
    if (!goalExplosions || still || calm) return () => undefined;
    return kickCamera(THREE, camera, goalExplosions.kick(camera.position, camera.getWorldDirection(new THREE.Vector3())), kicks++);
  };
  /** What a goal's explosion does to the picture so far: bends it, and (never for who asked for less motion) blurs it and turns it toward its color. */
  const blowUp = (pass: GameDisplayPass, explosions: GoalExplosions) => {
    if (explosions.over.any()) explosions.over.draw(renderer, camera, pass.seen());
    if (calm) return;
    const { color, share } = explosions.wash(camera);
    if (explosions.blur.any()) explosions.blur.draw(renderer, pass.seen());
    pass.wash(color, share);
  };
  /** Leaves the map out of the view, when the visitor wants none. */
  const leaveOut = () => { view.hide(mapHidden ? stillCourt : null); };
  const frame = () => {
    if (making === courtTurn) {
      drawingScale.pause();
      before?.once(drawPlain);
      return;
    }
    const now = performance.now();
    // A stalled frame (a hidden tab) does not fling the camera
    const seconds = Math.min((now - drawn) / 1000, 0.1);
    drawn = now;
    card?.begin();
    moveCamera(seconds);
    showGoals(true);
    const steady = kicked();
    clearView();
    view.next();
    crowd?.look();
    // A Spartan may have come since: its materials take the shadows too (one look every second or so)
    if (display && ++cascadeFrames % 60 === 0) joinNewcomers();
    sunMaps();
    camera.updateMatrixWorld();
    if (shadowDue) drawOnce();
    else copies?.seenBy(camera);
    leaveOut();
    view.see(camera, drawCourt);
    // Only while a hammer's blast is out: what it bends and lights is the picture so far
    if (display && hammerBlasts?.over.any()) hammerBlasts.over.draw(renderer, camera, display.seen());
    if (display && goalExplosions) blowUp(display, goalExplosions);
    let armed = false;
    if (mode === 'first') {
      lightArms();
      // The floor shows the court, not the arms and the sword that are drawn over it
      occlusion?.takeMirrored();
      armed = firstPerson.draw(renderer, camera);
    }
    const smoothing = temporal;
    if (smoothing) {
      smoothing.straighten(camera);
      const going = [...actors].filter(([, { group }]) => group.visible).map(([id, { group }]) => [id, { position: group.position, yaw: group.rotation.y }] as const);
      display?.end(graded => smoothing.resolve(graded, going, armed), preparing === 0);
      drawTags();
    } else display?.end(undefined, preparing === 0);
    if (mirrored && !mirrored.drawn && ++mirrored.frames > VOLUME_AFTER_FRAMES && !unpacking) drawVolume(mirrored);
    card?.end();
    if (preparing > 0 || loading > 0) drawingScale.pause();
    drawingScale.frame(now, performance.now() - now);
    steady();
  };
  const resizer = new ResizeObserver(resize);
  resizer.observe(canvas);
  resize();
  // Off screen, nothing is drawn, unless it is being recorded
  let unseenToo = false;
  /** Who is told of each picture. */
  let told: (() => void) | null = null;
  const tellingFrame = () => {
    frame();
    told?.();
  };
  const draw = () => renderer.setAnimationLoop(seen || unseenToo ? tellingFrame : null);
  const watcher = new IntersectionObserver(entries => {
    if (disposed) return;
    seen = entries.some(e => e.isIntersecting);
    drawn = performance.now();
    draw();
  });
  watcher.observe(canvas);
  renderer.setAnimationLoop(tellingFrame);

  // The browser can take the context away (a phone out of GPU memory): stop, and say so rather than show an empty box
  const onLost = (event: Event) => {
    event.preventDefault();
    renderer.setAnimationLoop(null);
    // Which GPUs give out on what: the theater as it was (read before it is let go of)
    log.warn('The theater lost its WebGL', undefined, facts());
    disposed = true;
    lost();
  };
  canvas.addEventListener('webglcontextlost', onLost);

  /**
   * Turns a player the way they face. A film's angle turns from +x toward +y, which is the scene's -z: the same turn
   * about the scene's up. Where the film has no aim for a life, they face the way they move; standing, they stay as
   * they were, or face the court's middle when just `back` (never the way an earlier life left them).
   */
  const face = (group: Group, moment: PlayerMoment, back: boolean) => {
    const known = moment.yaw ?? moment.heading;
    if (known !== null)
      group.rotation.y = known;
    else if (back)
      group.rotation.y = group.position.x < center.x ? 0 : Math.PI;
  };

  /** The bones a model's gait moves, as its stance holds them now; null for a model without them (it stays as posed). */
  const rigOf = (model: Object3D): Rig | null => {
    const joint = (name: string): Joint | null => {
      const bone = model.getObjectByName(name);
      return bone?.parent ? { bone, parent: bone.parent, rest: bone.quaternion.clone() } : null;
    };
    const [leftThigh, leftKnee, rightThigh, rightKnee, spine] =
      [joint(rigBones.leftThigh), joint(rigBones.leftKnee), joint(rigBones.rightThigh), joint(rigBones.rightKnee), joint(rigBones.spine)];
    return leftThigh && leftKnee && rightThigh && rightKnee && spine ? { model, leftThigh, leftKnee, rightThigh, rightKnee, spine } : null;
  };
  const across = new THREE.Vector3();
  const upright = new THREE.Vector3(0, 1, 0);
  const facing = new THREE.Quaternion();
  const scratch = { parent: new THREE.Quaternion(), turned: new THREE.Quaternion(), also: new THREE.Quaternion() };
  /** Turns a bone from its stance by an angle about the Spartan's side-to-side axis, then (the body, in a swing) about the upright. */
  const turnJoint = (joint: Joint, angle: number, twist = 0) => {
    joint.parent.getWorldQuaternion(scratch.parent);
    scratch.turned.setFromAxisAngle(across, angle);
    if (twist !== 0) scratch.turned.premultiply(scratch.also.setFromAxisAngle(upright, twist));
    joint.bone.quaternion.copy(scratch.parent).invert().multiply(scratch.turned).multiply(scratch.parent).multiply(joint.rest);
  };
  /** Holds a Spartan's body as its gait says. Its front is +x, so its side-to-side axis is its own z. */
  const pose = (rig: Rig, gait: Gait) => {
    rig.model.getWorldQuaternion(facing);
    across.set(0, 0, 1).applyQuaternion(facing);
    // The body bows forward (the other way about that axis from a leg swinging forward)
    turnJoint(rig.spine, -gait.lean, gait.twist);
    // A thigh before its knee: the knee bends from where the thigh now is
    turnJoint(rig.leftThigh, gait.leftThigh);
    turnJoint(rig.leftKnee, gait.leftKnee);
    turnJoint(rig.rightThigh, gait.rightThigh);
    turnJoint(rig.rightKnee, gait.rightKnee);
  };

  const sets = new Map<WeaponClass, ClipSet>();
  /** Shows what the film says is in a Spartan's hands (a weapon or nothing), and hides every other weapon part (the mixer keeps one action a clip, however often they change). */
  const hold = (actor: Actor, mixer: AnimationMixer, weapon: HeldClass): boolean => {
    if (actor.holding === weapon) return false;
    actor.held?.stop();
    actor.holding = weapon;
    actor.stowed?.show(weapon, replay.grifball);
    if (actor.weapons.length > 0) {
      showWeapon(actor.weapons, weapon);
      return true;
    }
    const clip = actor.holds[weapon];
    actor.held = clip ? mixer.clipAction(clip) : null;
    actor.held?.play();
    return true;
  };
  /**
   * The clips to pose a weapon class with, and the class they are of: its own, or until those have come another's (a
   * hammer's stride with the ball beats legs that stop). Null while no class's have come.
   */
  const clipsFor = (weapon: WeaponClass): [WeaponClass, ClipSet] | null => {
    for (const from of [weapon, ...weaponClasses]) {
      const set = sets.get(from);
      if (set) return [from, set];
    }
    return null;
  };
  const setOf: SetOf = weapon => clipsFor(weapon)!;
  const mover = playerMover(replay, metersPerFoot);
  /** Every file's clips as poses, and what every Spartan's death is made of once its file has come. */
  const library = poseLibrary();
  let deaths: DeathLibrary | null = null;
  let poser = spartanPoser(library);
  const move = bodyMover(THREE);
  /** The poses the visitor made. */
  const byHand = handPoses(THREE, replay.tickRate);
  /**
   * Poses a Spartan with the game's clips for what the film says they are doing. False when there are none to pose
   * it with (the file has not come, or could not be read): the caller swings its legs instead.
   */
  const animate = (actor: Actor, moment: PlayerMoment): boolean => {
    const weapon = weaponClassOf(moment.weapon, moment.hasBall);
    const found = clipsFor(weapon);
    if (!actor.mixer || !actor.model || !found) return false;
    const [used, set] = found;
    const posing = mover.pose(moment, actor.group.rotation.y, used, set, sets.get('ball')?.facts.get('combat:ball:throw_ball'), setOf);
    const { x, y, throwing, change } = posing;
    actor.bones ??= modelBones(library.bones!, actor.model);
    actor.pose ??= poseOf(actor.bones.length);
    if (!poser.pose(posing, used, moment.seconds * replay.tickRate, replay.tickRate, actor.pose)) return false;
    // The film's places are steps of 4 cm: smoothed, a runner glides and one who stands is still
    actor.group.position.x = x * metersPerFoot;
    actor.group.position.z = -y * metersPerFoot;
    if (actor.body) asPosed(actor.body);
    if (actor.stance) {
      actor.stance.stop();
      actor.stance = null;
      actor.mixer.update(0);
    }
    // What is in their hands is what the film says, whichever class's clips move them
    if (hold(actor, actor.mixer, throwing ? 'none' : heldClassOf(moment.weapon, moment.hasBall))) actor.mixer.update(0);
    putPose(actor.pose, actor.bones);
    // The clips keep a Spartan over its own origin with its feet on the floor
    actor.model.position.y = 0;
    // With the game's own poses for an aim the chest and the hips are turned already
    if (actor.body) move(actor.body, poser.aims(used) ? { ...change, turn: 0, pitch: 0 } : change);
    return true;
  };

  /**
   * How the watched player's own arms are posed at a moment (their feet at `feet`, facing `yaw`): the game's first-person
   * clips for what they hold, synced to what the film says they did. Null when their hands hold nothing of Grifball's (empty
   * hands, or the rifle of a spawn): nothing is drawn then.
   */
  const firstPersonPoseOf = (moment: PlayerMoment, feet: Triple, yaw: number): FirstPersonPose | null => {
    const tick = moment.seconds * replay.tickRate;
    const motion = firstPersonMotion(replay, moment, tick, metersPerFoot);
    const weapon = firstPersonWeapon(motion, moment.weapon, moment.hasBall, firstPerson.facts('ball')?.get('throw_weapon')?.duration);
    if (weapon === null) return null;
    const shot = eyeShot(feet, yaw, moment.pitch);
    const [ax, ay, az] = [shot.target[0] - shot.position[0], shot.target[1] - shot.position[1], shot.target[2] - shot.position[2]];
    return {
      player: moment.player.id,
      weapon,
      layers: firstPersonLayers(weapon, firstPerson.facts(weapon) ?? new Map(), motion),
      ball: moment.hasBall,
      eye: shot.position,
      yaw,
      // The aim as the eye shot has it (no steeper than the camera ever looks)
      pitch: Math.atan2(ay, Math.hypot(ax, az)),
    };
  };

  const loader = new GLTFLoader();
  // The lighter courts have their geometry compressed (EXT_meshopt_compression)
  loader.setMeshoptDecoder(MeshoptDecoder);
  /** A model's file, its pictures drawn as sharp at a slant as the GPU allows. */
  const loadModel = async (url: string, arrived?: () => void): Promise<GLTF> => {
    // The court goes before whatever else the page asks for (`arrived` is only the court's)
    const answer = await fetch(url, arrived ? { priority: 'high' } : undefined);
    if (!answer.ok) throw new Error(`${answer.status} for ${url}`);
    const file = await answer.arrayBuffer();
    arrived?.();
    const gltf = await loader.parseAsync(file, THREE.LoaderUtils.extractUrlBase(url));
    sharpenTextures(THREE, gltf.scene, drawing.anisotropy);
    releaseDecodedPictures(THREE, gltf.scene);
    return gltf;
  };
  let realCourt: Group | null = null;
  // The real court's own scoreboard (gameScoreboard.ts), and the score it was last asked to show
  let scoreboard: ScoreboardView | null = null;
  /** The hammers' blasts, when the court's file has what the game draws them with. */
  let hammerBlasts: HammerBlasts | null = null;
  /** What the goals set off, when the court's file has it. */
  let goalExplosions: GoalExplosions | null = null;
  const goals = explosionsOf(replay, court).map(({ tick, at }) => ({ tick, at: toScene(replay, at.x, at.y, at.z, true) }));
  const explosionsAt = (seconds: number, lasts: number): Explosion[] => goals.map(({ tick, at }) => ({ seed: tick, since: seconds - tick / replay.tickRate, at })).filter(e => e.since >= 0 && e.since < lasts);
  /** A goal's explosion is worked out as a frame is drawn, for where the camera is then (it may move while the match stands still); that there is none, as soon as there is. */
  const showGoals = (drawing: boolean) => {
    if (!goalExplosions) return;
    const going = explosionsAt(shownAt, goalExplosions.seconds);
    if (drawing === going.length > 0) goalExplosions.show(going, camera.position);
  };
  let scores: readonly number[] = [];
  /** The largest side this device keeps a Spartan's pictures at (spartanTexture). */
  const spartanTextureHere = (): number => {
    if (onPhone()) return spartanTextureOnPhone;
    const memory = (navigator as { deviceMemory?: number }).deviceMemory;
    const roomy = (memory === undefined || memory >= ROOMY_GB) && drawing.gpu.maxTextureSize >= spartanTexture * 2;
    return roomy ? spartanTexture : spartanTextureOnSmallDesktop;
  };
  /** Whether the real court's showing was logged: once a theater. */
  let courtLogged = false;
  /**
   * The GPU and what the theater holds, for the logs: set beside a lost WebGL, they say which GPUs give out on which
   * textures; beside a court that shows, which manage it.
   */
  const facts = () => ({
    'gpu.name': drawing.gpu.name ?? 'unknown',
    'gpu.max_texture_size': drawing.gpu.maxTextureSize,
    'device.memory_gb': (navigator as { deviceMemory?: number }).deviceMemory,
    'screen.width': window.innerWidth,
    'screen.height': window.innerHeight,
    'screen.pixel_ratio': window.devicePixelRatio,
    'input.touch': window.matchMedia('(pointer: coarse)').matches,
    'theater.phone_caps': onPhone(),
    'theater.spartans': [...actors.values()].filter(actor => actor.model).length,
    'theater.arms': firstPerson.scene.children.filter(child => child.name.startsWith('arms-')).length,
    'theater.real_court': realCourt !== null,
    'theater.texture_mb': Math.round((textureMegabytes(THREE, scene) + textureMegabytes(THREE, firstPerson.scene) + (coatings?.megabytes() ?? 0)) * 10) / 10,
  });
  /** Pieces drawn as sets of one. */
  const ones = new WeakSet<Object3D>();
  /** A piece as a set of one (setOfOne) with the game's look, whose shaders are long to make; the lake's water stays what it is. */
  const inSets = (mesh: Mesh): Mesh => {
    if (!occlusion || ones.has(mesh) || !mayBeSet(mesh) || water?.waters.has(mesh)) return mesh;
    const set = setOfOne(THREE, mesh);
    ones.add(set);
    if (first?.pieces.has(mesh)) {
      first.remove(mesh);
      first.add(set);
    }
    return set;
  };
  /**
   * A whole map is a couple of thousand pieces, most of them the same few rocks and trees placed again and again far from
   * the court: each such set is drawn in one go. So are the same few near it (`sets`), where a copy that stands in the way
   * of the view is hidden by itself. `parts` is all that may have to get out of the way.
   */
  const gatherPieces = (model: Object3D, board: ScoreboardView | null) => {
    const parts: typeof standing = [];
    const far = new Map<string, Mesh[]>(), near = new Map<string, { mesh: Mesh, box: Box3 }[]>(), lone: { mesh: Mesh, box: Box3 }[] = [];
    const sameAs = ({ geometry, material }: Mesh) => `${geometry.uuid} ${(material as Material).uuid}`;
    const alone = ({ mesh, box }: { mesh: Mesh, box: Box3 }) => {
      const layers = mesh.layers.mask;
      if (box.max.y > standsFrom) parts.push({ box, hidden: false, hide: hidden => { if (!copies?.hide(mesh, 0, hidden)) mesh.layers.mask = hidden ? hiddenMask : layers; } });
    };
    model.traverse(part => {
      const mesh = part as Mesh;
      // A segment of the scoreboard is shown by the score alone: it is never drawn with others in one go, nor shown again for being out of the view's way
      if (!mesh.isMesh || board?.has(mesh)) return;
      // A court that comes with its far objects already instanced (EXT_mesh_gpu_instancing) keeps them as they are
      if ((mesh as InstancedMesh).isInstancedMesh && !ones.has(mesh)) {
        (mesh as InstancedMesh).computeBoundingSphere();
        return;
      }
      const box = new THREE.Box3().setFromObject(mesh);
      const reach = Math.hypot(box.clampPoint(center, met).x - center.x, met.z - center.z);
      if (ones.has(mesh)) lone.push({ mesh, box });
      else if (reach > farFrom && !Array.isArray(mesh.material)) {
        far.set(sameAs(mesh), [...(far.get(sameAs(mesh)) ?? []), mesh]);
      } else if (mayJoin(mesh)) near.set(sameAs(mesh), [...(near.get(sameAs(mesh)) ?? []), { mesh, box }]);
      else lone.push({ mesh, box });
    });
    for (const { mesh, box } of lone) alone({ mesh: inSets(mesh), box });
    const fromModel = new THREE.Matrix4().copy(model.matrixWorld).invert();
    for (const placed of far.values()) {
      if (placed.length < 2) {
        inSets(placed[0]);
        continue;
      }
      const together = oneOf(THREE, placed, fromModel);
      together.name = `far-${placed[0].name}`;
      model.add(together);
    }
    const sets = new Set<Object3D>();
    for (const pieces of near.values()) {
      if (pieces.length < 2) {
        pieces.forEach(({ mesh, box }) => alone({ mesh: inSets(mesh), box }));
        continue;
      }
      const together = oneOf(THREE, pieces.map(({ mesh }) => mesh), fromModel);
      together.name = `near-${pieces[0].mesh.name}`;
      model.add(together);
      sets.add(together);
      first?.add(together);
      pieces.forEach(({ box }, copy) => { if (box.max.y > standsFrom) parts.push({ box, hidden: false, hide: hidden => { copies?.hide(together, copy, hidden); } }); });
    }
    return { parts, sets };
  };
  /** The plain pieces of a court with the game's look in a few drawings (gameBatches.ts), once it is lit and gathered; null when they stay as they are. */
  const inBatches = (model: Object3D, board: ScoreboardView | null): Batches | null => {
    const joined = asJoined;
    if (!occlusion || !joined || !canBatch(renderer)) return null;
    const made = batchPieces(THREE, model, part => isFarPiece(part) || !!water?.waters.has(part), part => board?.segmentOf(part));
    for (const { mesh, from } of made?.batches ?? []) {
      for (const set of from.keys()) first?.remove(set);
      first?.add(mesh);
    }
    made?.materials.forEach(material => joined(material));
    return made;
  };
  /** Bumped when the real court is no longer wanted, so one still being loaded is let go of when it arrives. */
  let courtTurn = 0;
  /** Told when it is bumped: a court on its way gives up its turn at the card. */
  let overtaken: () => void = () => undefined;
  const nextCourt = (): number => {
    overtaken();
    return ++courtTurn;
  };
  /** Makes the court's shaders and passes ready before it is drawn, once what they depend on has come: for one that went meanwhile, nothing. */
  const makeReady = async (turn: number, pictures: Promise<unknown>, jobs?: readonly (() => void)[]) => {
    making = turn;
    try {
      // (the cubemap is drawn once it has come, which would wait for every shader being made)
      const gone = () => disposed || turn !== courtTurn;
      if (!gone()) await Promise.race([Promise.all(coming), new Promise<void>(go => { overtaken = go; })]);
      // What has come was long to unpack, and the rehearsal is long too: a frame of the plain court between them
      await aFrame();
      if (gone()) return;
      await makeShaders(view.scene, { pictures, passes: rehearse(), jobs, gone, ...(before ? { slice: COURT_SLICE } : { few: 0 }) });
    } finally {
      // (another court's may be being made since)
      if (making === turn) making = null;
      before = null;
    }
  };
  /** Puts a real court (or none) in the place of the one there, which is let go of. */
  const exchangeCourt = (next: Group | null) => {
    if (realCourt && realCourt !== next) {
      scene.remove(realCourt);
      releaseModel(THREE, scene, realCourt);
    }
    realCourt = next;
  };
  /** Takes the real court away: the plain one shows, with its look. */
  const dropCourt = () => {
    if (!realCourt) return;
    exchangeCourt(null);
    ballStand = null;
    copies = stillCourt = batched = null;
    scoreboard = null;
    standing = [];
    plain.visible = true;
    plainLook();
    // One that was still being made: the players' shaders as they were are all made, those they were to have are not.
    // After its light has gone: what takes that away counts on finding what it joined
    before?.forGood();
    for (const mark of lying) mark.part.position.y = mark.over;
    showAgain();
  };
  let outlinesOn = true;

  /** The Spartans in a few drawings (replayCrowd.ts), while none is on its way; null until then, and where they do not share their pictures. */
  let crowd: Crowd | null = null, arriving = 0, crowdDue: ReturnType<typeof setTimeout> | undefined;
  const gatherCrowd = async () => {
    // Nothing that is drawn is exchanged while the plain court plays on: it is remembered as it is
    if (before) {
      crowdSoon();
      return;
    }
    crowd?.open();
    crowd = null;
    const turn = crowdDue, gone = () => disposed || turn !== crowdDue || arriving > 0;
    const bodies = [...actors.values()].flatMap(({ model, color }) => (model ? [{ model, color }] : []));
    try {
      const made = await makeCrowd(THREE, bodies, () => crowdOutline(THREE), gone);
      if (!made) return;
      // Each is drawn by itself until then, so the picture goes on
      await atCard(() => makeShaders(made.root, { gone }));
      if (gone()) {
        made.open();
        return;
      }
      made.outlines(outlinesOn);
      made.close();
      scene.add(made.root);
      crowd = made;
    } catch (error) {
      log.warn('The Spartans could not be drawn together: each is by itself', { error: String(error) });
    }
  };
  /** Once no Spartan has come for a moment. */
  const crowdSoon = () => {
    clearTimeout(crowdDue);
    if (coatings && !onPhone() && !disposed && arriving === 0) crowdDue = setTimeout(() => void gatherCrowd(), CROWD_AFTER_MS);
  };

  /** Puts the ball with its carrier: in the hand the game's clips hold it in, or without them (or the bone) held out ahead. */
  const carry = (actor: Actor, posed: boolean) => {
    const { x, y, z } = actor.group.position;
    const yaw = actor.group.rotation.y;
    if (posed && actor.grip) actor.grip.getWorldPosition(ball.position);
    else ball.position.set(x + Math.cos(yaw) * carryAhead, y + carryHeight, z - Math.sin(yaw) * carryAhead);
  };
  /** The ball where `carrier` has it (carry), else where it flies or lies as the film has it; without that, on its stand as the map places it there, or on the floor. */
  const showBall = (carrier: Actor | null, lying: LoosePlace | null) => {
    ball.visible = carrier !== null || lying !== null;
    ballLook.show(carrier?.color ?? null);
    // The film's turn, in the scene's axes: its up is the scene's, its +y the scene's -z
    const [tx, ty, tz, tw] = (carrier ? null : lying?.turn) ?? [0, 0, 0, 1];
    ballModel?.quaternion.set(tx, tz, -ty, tw);
    if (carrier || !lying) return;
    if (lying.z != null) {
      const [x, y, z] = toScene(replay, lying.x, lying.y, lying.z, true);
      // The plain court has one floor and no stand
      ball.position.set(x, realCourt && !before ? y : Math.max(y, ballRest), z);
      return;
    }
    const [x, , z] = toScene(replay, lying.x, lying.y, null);
    const stand = ballModel && ballStand && !before && Math.hypot(ballStand.x - x, ballStand.z - z) < standReach ? ballStand : null;
    ball.position.set(x, stand ? stand.y + ballOnStand : ballRest, z);
  };
  /** What was last shown, to show again when something that changes it arrives (clips, a model, the court) while the replay is stopped. */
  let shown: [readonly PlayerMoment[], LoosePlace | null, number | undefined] | null = null;
  /** Where the film is, in seconds: what comes and goes by the film (a flock of birds) does by this. */
  let shownAt = replay.start / replay.tickRate;
  const showAgain = () => {
    if (shown) api.show(...shown);
  };

  /** The light and background of the plain court. */
  const plainLook = () => {
    hemisphere.color.set(HEMISPHERE_SKY);
    hemisphere.groundColor.set(HEMISPHERE_GROUND);
    sky?.dispose();
    sky = null;
    scene.background = null;
    courtSun = null;
  };

  /**
   * The game's own sky behind the real court and its display transform over the frame, on a desktop whose renderer can
   * draw into targets, when the court's file carries the level's dws and the game's grade table (both or neither: the
   * sky's light is the game's, which only its display shows as the game does): the sun light turned to its sun. Whether
   * they are shown; when they cannot be built that is said and the court keeps the sky it had.
   */
  const gameSky = (model: Object3D, sun: InstanceType<Three['DirectionalLight']>, middle: InstanceType<Three['Vector3']>): boolean => {
    const environment: unknown = model.userData['environment'];
    const settings = gameLit(environment) ? readGameSky(environment) : null;
    const shown = settings ? readGameDisplay(environment) : null;
    const renderer = drawing.renderer as unknown as Partial<SkyRenderer & DisplayRenderer>;
    if (!settings || !shown || typeof renderer.setRenderTarget !== 'function' || typeof renderer.getRenderTarget !== 'function' || typeof renderer.getDrawingBufferSize !== 'function') return false;
    let made: GameDisplayPass | null = null;
    const towardSun = sunInScene(THREE, settings.sun);
    try {
      // The frame takes the camera's exposure whole, in the pass: the sky, the effects and the fog are in the game's units
      // (a phone's frame has the display alone: no bloom, no metering, no temporal smoothing)
      made = onPhone() ? gameDisplayPass(THREE, renderer as DisplayRenderer, shown, GAME_EXPOSURE_EV, null, false)
        : gameDisplayPass(THREE, renderer as DisplayRenderer, shown, GAME_EXPOSURE_EV, undefined, undefined, canBloom(renderer as DisplayRenderer), towardSun);
      // The blue of the walls takes the camera's exposure in its opacity too, as it moves
      exposeLightBeams(model, made.exposed);
      const built = gameSkyMesh(THREE, renderer as SkyRenderer, settings, replay.floor * metersPerFoot);
      scene.add(built.mesh);
      // The sun's and the lights' diffuse light as the game gives it, and the map's own reflection volume
      const { diffused, mirror } = gameSurfaces(model, built.mesh, environment);
      // The court's reflections rise at a grazing angle as far as the game's do
      const grazed = { uniforms: gameGrazingUniforms(), ready: new WeakSet<Material>() };
      withGameGrazing(model, grazed.uniforms, grazed.ready);
      grazing = grazed;
      // The game's atmospheric fog over the court, through the sky's own tables
      const fog = GAME_FOG_ACTIVE ? readGameFog(environment) : null;
      const fogged = fog ? { uniforms: gameFogUniforms(THREE, (built.mesh.material as InstanceType<Three['ShaderMaterial']>).uniforms, fog, replay.floor * metersPerFoot, 1), ready: new WeakSet<Material>() } : null;
      // After the fog's uniforms: the beacons' fogged systems read them (their own shaders, not the lit materials below)
      const sights = gameSights(model, environment, fogged?.uniforms ?? null, made.exposed);
      if (fogged) withGameFog(model, fogged.uniforms, fogged.ready);
      // The stars are behind the fog as the sky is: what of them it lets through
      if (fogged && sights.stars) starsThroughFog(sights.stars, fogged.uniforms);
      fogging = fogged;
      // The court lit as the game lights it (GAME_LIGHT_SCALE): the game's sky light on every lit material, no white
      // hemisphere, the map's sun; the sky's own picture in place of the room's, for the reflections alone
      const ambient = readGameAmbient(environment);
      const lit = ambient ? { uniforms: gameAmbientUniforms(THREE, ambient), ready: new WeakSet<Material>() } : null;
      if (lit) withGameAmbient(THREE, model, lit.uniforms, lit.ready);
      skyLit = lit;
      const holder = new THREE.Scene();
      holder.add(built.mesh);
      let skyLight: ReturnType<NonNullable<typeof drawing.environmentOf>> | null = null;
      try {
        // INFERRED: the reflected sky is the level's own, not the map's brighter one (asLevelSky)
        skyLight = asLevelSky((built.mesh.material as InstanceType<Three['ShaderMaterial']>).uniforms, settings, () => drawing.environmentOf?.(holder) ?? null);
      } finally {
        scene.add(built.mesh);
      }
      if (skyLight) scene.environment = skyLight.texture;
      // The sky too takes the fog, as the farthest thing it covers: after its picture for the reflections is made, which
      // is of the level's own sky, without the haze the fog pass lays over the frame
      const skyUniforms = (built.mesh.material as InstanceType<Three['ShaderMaterial']>).uniforms;
      if (fogged) fogTheSky(built.mesh.material as InstanceType<Three['ShaderMaterial']>, fogged.uniforms);
      scene.environmentIntensity = GAME_SKY_REFLECTION;
      // EXACT: what no reflection volume covers mirrors the level's global cubemap, not a sky (gameCubemap.ts), once its
      // picture has loaded; a file without it keeps the level's sky above. And the level's cloud shadows on the sun
      const dimmed = globalMirror(model, environment, !!mirror?.baked, surroundings => {
        skyLight?.dispose();
        skyLight = surroundings;
        scene.environment = surroundings.texture;
      });
      const clouded = cloudShadows(model, environment, settings.sun);
      hemisphere.intensity = 0;
      sun.color.setRGB(...settings.sunLight, THREE.LinearSRGBColorSpace);
      sun.intensity = GAME_LIGHT_SCALE;
      const pass = made;
      display = pass;
      sky = {
        dispose: () => {
          scene.remove(built.mesh);
          built.dispose();
          skyLight?.dispose();
          scene.environment = drawing.environment;
          scene.environmentIntensity = 1;
          hemisphere.intensity = HEMISPHERE_INTENSITY;
          sights.remove();
          // What stays in the scene (a Spartan) keeps the shaders: the fog and the sky light switched off in them
          if (fogged) (fogged.uniforms.gameFogB.value as InstanceType<Three['Vector4']>).x = 0;
          if (fogging === fogged) fogging = null;
          if (lit) {
            lit.uniforms.gameSkyReach.value = 0;
            lit.uniforms.gameSkyPicture.value = 1;
          }
          if (skyLit === lit) skyLit = null;
          grazed.uniforms.gameGrazing.value = 0;
          if (grazing === grazed) grazing = null;
          dimmed?.off();
          clouded?.off();
          plainSurfaces(diffused, mirror);
          pass.dispose();
          if (display === pass) display = null;
        },
      };
      sun.position.copy(sunInScene(THREE, settings.sun).multiplyScalar(span * SUN_DISTANCE_SPANS)).add(middle);
      const shining = sky;
      const unshade = onPhone() ? shadeOnce(model, sun, middle) : shadeCourt(model, sun, middle, renderer as AoRenderer, pass, [fogged?.ready, lit?.ready, grazed.ready, mirror?.ready, diffused?.ready, dimmed?.ready, clouded?.ready]);
      // The probes' light comes later: it is told of it then (lightByProbes)
      const unswitch = armLight({
        sun, middle, cascades: cascades?.csm ?? null, rays: towardSun, sky: skyUniforms, ambient: lit?.uniforms ?? null, fog: fogged?.uniforms ?? null, clouds: clouded?.show ?? null, scene,
      });
      sky = { dispose: () => {
        unswitch();
        shining?.dispose();
        unshade();
      } };
      return true;
    } catch (error) {
      made?.dispose();
      log.warn('The game\'s sky could not be built: the court keeps its own', error);
      return false;
    }
  };

  /** Makes what the visitor's own light is put on a court by, and puts it on when there is one. Gives what lets go of it. */
  const armLight = (parts: LightParts): (() => void) => {
    const made = lightSwitch(THREE, parts);
    lighting = made;
    if (ownLight) made.set(ownLight);
    return () => { if (lighting === made) lighting = null; };
  };

  /**
   * The level's global cubemap in place of the sky the court mirrors (gameCubemap.ts), when the court's file carries it
   * and the graphics can draw a surroundings picture: every lit standard material of the court takes the sky visibility
   * on what it mirrors, and `mirrored` is given the cubemap's surroundings picture once the cubemap's own has loaded.
   * A `baked` court mirrors its own cubemaps instead: the level's is for the players alone.
   * Gives the materials done and what takes it off again; null without a cubemap.
   */
  const globalMirror = (model: Object3D, environment: unknown, baked: boolean, mirrored: (surroundings: Surroundings) => void) => {
    const cubemap = drawing.environmentOf ? readGameCubemap(environment) : null;
    if (!cubemap) return null;
    const uniforms = gameCubemapUniforms(THREE), ready = new WeakSet<Material>();
    if (!baked) withGameCubemap(THREE, model, uniforms, ready);
    let gone = false;
    const drawnSurroundings = globalSurroundings(THREE, cubemap, url => new THREE.TextureLoader().loadAsync(url), holding => drawing.environmentOf?.(holding) ?? null).then(surroundings => {
      if (!surroundings) return;
      if (gone) {
        surroundings.dispose();
        return;
      }
      mirrored(surroundings);
      // Inside the map's reflection volume nothing is changed: that cubemap has its own visibility
      const volume = readGameReflectionVolumes(environment)[0];
      showCubemap(uniforms, cubemap, volume ? volumeInScene(THREE, model, volume) : null);
    }).catch((error: unknown) => log.warn('The level\'s global cubemap could not be drawn: the court mirrors the level\'s sky', error));
    coming.push(drawnSurroundings);
    return { ready, off: () => { gone = true; showCubemap(uniforms, null); } };
  };

  /**
   * The level's cloud shadows on the sun's direct light (gameCloudShadows.ts), when the court's file carries them: on
   * every lit material of the court once their picture has loaded. `sun` is the way to the sun, in the game's axes.
   * Gives the materials done and what takes them off again; null without them.
   */
  const cloudShadows = (model: Object3D, environment: unknown, sun: readonly number[]) => {
    const clouds = readGameCloudShadows(environment);
    if (!clouds) return null;
    let gone = false, here = false, shown = true;
    const say = () => { uniforms.gameCloudOn.value = here && shown && !gone ? on : 0; };
    const picture = new THREE.TextureLoader().load(clouds.picture, () => { here = true; say(); });
    const uniforms = gameCloudUniforms(THREE, clouds, picture, sun, replay.floor * metersPerFoot), ready = new WeakSet<Material>();
    const on = uniforms.gameCloudOn.value;
    uniforms.gameCloudOn.value = 0;
    withGameCloudShadows(THREE, model, clouds, uniforms, ready);
    return { ready, show: (now: boolean) => { shown = now; say(); }, off: () => { gone = true; say(); picture.dispose(); } };
  };

  /**
   * How the court's surfaces take light with the game's sky: the sun's and the lights' diffuse light as the game gives
   * it (gameDiffuse.ts; null where three.js's shader is not the one known), and the map's own reflection volume when
   * the court's file carries one (gameReflectionVolume.ts; its cubemap is drawn once the court shows: frame).
   */
  const gameSurfaces = (model: Object3D, skyMesh: Object3D, environment: unknown) => {
    const diffused = withGameDiffuseChunk(THREE) ? { uniforms: gameDiffuseUniforms(), ready: new WeakSet<Material>() } : null;
    if (diffused) withGameDiffuse(model, diffused.uniforms, diffused.ready);
    diffusing = diffused;
    const volume = drawing.environmentOf ? readGameReflectionVolumes(environment)[0] : undefined;
    const uniforms = gameVolumeUniforms(THREE), baked = drawing.environmentOf && readGameLightProbes(environment) ? gameBakedUniforms(uniforms) : null;
    // The level's sky, a dusk its map has not, is left for what lies outside the volume where there is nothing better
    uniforms.gameVolumeAll.value = onPhone() ? 1 : 0;
    const mirror: typeof mirrored = volume || baked
      ? { volume: volume ?? null, court: model, sky: skyMesh, frames: 0, drawn: false, made: [], uniforms, baked, ready: new WeakSet<Material>() } : null;
    if (mirror?.baked) withGameBakedMirrors(THREE, model, mirror.baked, mirror.ready);
    else if (mirror) withGameReflectionVolume(THREE, model, mirror.uniforms, mirror.ready);
    mirrored = mirror;
    return { diffused, mirror };
  };
  /** What stays in the scene keeps the shaders: three.js's own diffuse light again, the sky alone mirrored, the cubemap freed. */
  const plainSurfaces = (diffused: typeof diffusing, mirror: typeof mirrored) => {
    if (mirror) {
      showVolume(mirror.uniforms, null, null);
      if (mirror.baked) mirror.baked.gameMapMap.value = null;
      for (const cubemap of mirror.made.splice(0)) cubemap.dispose();
    }
    if (mirrored === mirror) mirrored = null;
    if (diffused) diffused.uniforms.gameDiffuse.value = 0;
    if (diffusing === diffused) diffusing = null;
  };

  /**
   * How the contact shading's picture and the light probes in it are for the court's cubemaps: worked out for each face of
   * a baked map's, which are lit as its frames are; left out of another's (the picture is of the view, not of the face).
   */
  const lightCubemaps = (mirror: NonNullable<typeof mirrored>) => {
    const shading = occlusion;
    if (!shading) return { lightFace: {}, giveBack: () => { /* Nothing was taken */ } };
    if (mirror.baked && shading.lit()) {
      // Without the lake, as each frame's: what the shading has seen takes it, and the lake would show the shade of its bed in what it mirrors
      const beforeFace = (from: InstanceType<Three['PerspectiveCamera']>, side: number) => (water ? water.shadeFace(from, side) : shading.draw(scene, from, side));
      return { lightFace: { beforeFace }, giveBack: () => { /* The next frame draws its own */ } };
    }
    const picture = shading.uniforms.gameAoMap, shaded = picture.value, unshaded = unshadedLayers(THREE);
    picture.value = unshaded;
    return { lightFace: {}, giveBack: () => {
      picture.value = shaded;
      unshaded.dispose();
    } };
  };

  /** The court's own cubemaps drawn one after the other, a step each time it is asked, and then given to its materials. */
  const cubemapsOf = function* (mirror: NonNullable<typeof mirrored>, lightFace: object): Generator<undefined, void> {
    // Those of another light, shown until these are there
    const before = mirror.made.splice(0);
    const drawnFrom = function* (position: [number, number, number]): Generator<undefined, Texture> {
      const cubemap: Surroundings = drawing.environmentOf!(scene, { position, near: camera.near, far: camera.far, drawnBy: (three, drawer, court, from) => filteredCubeInSteps(three, drawer, court, from, filter), ...lightFace });
      mirror.made.push(cubemap);
      while (cubemap.step?.()) yield;
      return cubemap.texture;
    };
    const inScene = mirror.volume ? volumeInScene(THREE, mirror.court, mirror.volume) : null;
    const placed = inScene ? yield* drawnFrom([...inScene.position]) : null;
    if (mirror.baked) mirror.baked.gameMapMap.value = yield* drawnFrom([0, BAKED_CUBEMAP_HEIGHT - replay.floor * metersPerFoot, 0]);
    showVolume(mirror.uniforms, placed, inScene);
    for (const cubemap of before) cubemap.dispose();
  };
  /** Has the court's own cubemaps drawn again, once the light has been left as it is for a moment. */
  const mirrorAgain = () => {
    if (!mirrored) return;
    mirrored.drawn = false;
    mirrored.drawing = undefined;
    mirrored.frames = VOLUME_AFTER_FRAMES - RELIT_AFTER_FRAMES;
  };

  /**
   * The next step of the reflection volume's cubemap (`cubemapsOf`), drawn once from the volume's place
   * (gameReflectionVolume.ts), a face a frame: the court and its sky as they are lit, without what moves or
   * a second drawing of the sun's shadow maps. The screen's contact shading, a picture of the view, is left out: a baked
   * map's has its own for each face (gameBakedMirrors.ts). The sky alone stays mirrored when it cannot be drawn.
   */
  const drawVolume = (mirror: NonNullable<typeof mirrored>) => {
    copies?.all();
    // What clears this moment's view stands in the game: the surfaces mirror it whatever the camera looked at
    showStanding();
    // Both fogs: the atmospheric one's strength and the volumetric one's density. The game's own capture has them
    const fogs = fogging && !GAME_VOLUME_FOG && !mirror.baked ? [fogging.uniforms['gameFogB'], fogging.uniforms['gameFogVolume']].flatMap(u => (u ? [u.value as { x: number }] : [])) : [];
    const fogged = fogs.map(fog => fog.x), reflections = scene.environmentIntensity;
    const shadows = (drawing.renderer as unknown as { shadowMap?: { autoUpdate: boolean } }).shadowMap, updating = shadows?.autoUpdate;
    const { lightFace, giveBack } = lightCubemaps(mirror);
    try {
      for (const fog of fogs) fog.x = 0;
      if (shadows) shadows.autoUpdate = false;
      // Nothing in the game's capture mirrors anything (gameBakedMirrors.ts)
      if (mirror.baked) scene.environmentIntensity = 0;
      mirror.drawing ??= cubemapsOf(mirror, lightFace);
      mirror.drawn = !!withTheCourtAlone(scene, new Set([mirror.court, mirror.sky]), () => mirror.drawing!.next()).done;
    } catch (error) {
      mirror.drawn = true;
      log.warn('The court\'s reflection volume could not be drawn: it mirrors the sky alone', error);
    } finally {
      scene.environmentIntensity = reflections;
      fogs.forEach((fog, index) => { fog.x = fogged[index]; });
      if (shadows && updating !== undefined) shadows.autoUpdate = updating;
      giveBack();
    }
  };

  /** The hammers' blasts, when the court's file has what the game draws them with. Gives what takes them away again. */
  const armHammers = (environment: unknown, load: (url: string) => InstanceType<Three['Texture']>, exposed: { value: number }): (() => void) => {
    const blast = readHammerBlast(environment);
    if (!blast) return () => undefined;
    const blasts = gameHammerBlast(THREE, blast, load, { behind, exposed });
    hammerBlasts = blasts;
    scene.add(blasts.group);
    return () => {
      blasts.group.removeFromParent();
      blasts.dispose();
      hammerBlasts = null;
    };
  };
  /** The goals' explosions, the same way. */
  const armGoals = (environment: unknown, load: (url: string) => InstanceType<Three['Texture']>, exposed: { value: number }): (() => void) => {
    const explosion = readGoalExplosion(environment);
    if (!explosion) return () => undefined;
    const explosions = gameGoalExplosion(THREE, explosion, load, { behind, exposed, perGameValue: GAME_LIGHT_SCALE });
    goalExplosions = explosions;
    scene.add(explosions.group);
    return () => {
      explosions.group.removeFromParent();
      explosions.dispose();
      goalExplosions = null;
    };
  };

  /**
   * What a court's file places with the game's sky, each when the file carries it: the sky dome's stars beside the sky,
   * and in the court file's own axes (the model's) the Forge beacons' effect, the map's other effects (its waterfall)
   * and the waterfall's streaks (the map's energy stream). All in the game's own units: the display pass takes the
   * camera's exposure for the whole frame. `fog` is the scene's fog, when it has one: the beacons' fogged systems take
   * it. Gives the stars' material (the fog covers them with the sky) and what takes them all away again.
   */
  const gameSights = (model: Object3D, environment: unknown, fog: Record<string, { value: unknown }> | null, exposed: { value: number }): { stars: InstanceType<Three['ShaderMaterial']> | null, remove: () => void } => {
    const textures = new THREE.TextureLoader();
    const load = (url: string) => textures.load(url);
    const starSphere = readGameStars(environment);
    const stars = starSphere ? gameStarsMesh(THREE, starSphere, load, 1, starsView(environment)) : null;
    if (stars) scene.add(stars.mesh);
    const band = readGameNebula(environment);
    const nebula = band ? gameNebulaMesh(THREE, band, load, 1, starsView(environment)) : null;
    if (nebula) scene.add(nebula.mesh);
    // The fog covers the band as it covers the stars
    if (nebula && fog) starsThroughFog(nebula.mesh.material, fog);
    const effect = readGameBeams(environment);
    const beams = effect ? gameBeams(THREE, effect, load, undefined, 1, fog) : null;
    if (beams) model.add(beams.group);
    const placedEffects = readGameEffects(environment);
    const effects = placedEffects ? gameEffects(THREE, placedEffects, load, undefined, 1, fog, { seconds: () => shownAt, seed: filmSeed(replay) }, { behind, exposed }) : null;
    if (effects) model.add(effects.group);
    const putOut = armHammers(environment, load, exposed), putOutGoals = armGoals(environment, load, exposed);
    const placedStream = readGameStream(environment);
    const stream = placedStream ? gameStream(THREE, placedStream, load, undefined, 1, fog, behind) : null;
    if (stream) model.add(stream.group);
    const teamBanners = readGameBanners(environment);
    const banners = teamBanners ? gameBanners(THREE, teamBanners, model, load) : null;
    if (banners) model.add(banners.group);
    return { stars: stars?.mesh.material ?? null, remove: () => {
      banners?.group.removeFromParent();
      banners?.dispose();
      stars?.mesh.removeFromParent();
      stars?.dispose();
      nebula?.mesh.removeFromParent();
      nebula?.dispose();
      beams?.group.removeFromParent();
      beams?.dispose();
      effects?.group.removeFromParent();
      effects?.dispose();
      stream?.group.removeFromParent();
      stream?.dispose();
      putOut();
      putOutGoals();
    } };
  };

  /**
   * The court under the game's sun, each step after what it depends on: the sun's cascaded shadows; the map's own
   * lights, in the game's units like the sun (after the cascades, which put their own light shader back); what the map
   * builds beyond the camera's far plane (its ring), kept in the picture (after the shadows, and after the fog and the
   * sky light: a far piece's copy of its material carries all three, so it joins the lists of those done, `joined`
   * the fog's and the sky light's, and their next look over the scene leaves it alone); the game's contact shading
   * (its GTAO) on the court's and the Spartans' lit materials. Gives what takes them away again.
   */
  const shadeCourt = (model: Object3D, sun: InstanceType<Three['DirectionalLight']>, middle: InstanceType<Three['Vector3']>, renderer: AoRenderer, pass: GameDisplayPass, joined: (WeakSet<Material> | undefined)[]): (() => void) => {
    const shading = castShadows(model, sun, middle);
    cascades = shading;
    const mapLights = gameLights(THREE, model.userData['environment'], GAME_LIGHT_SCALE, model);
    if (mapLights) model.add(mapLights);
    const far = keepFarMeshes(THREE, model, camera.far, camera.near);
    const known = (copy: Material) => { for (const ready of [...joined, shading?.ready]) ready?.add(copy); };
    far.materials.forEach(material => known(material));
    asJoined = known;
    const shade = gameAo(THREE, renderer);
    occlusion = shade;
    // What a baked map mirrors is looked for in the last frame first
    if (mirrored?.baked) shade.mirror(gameScreenMirrors(THREE, pass.target));
    const aside = pass.target.depthTexture;
    const mask = pass.composite && aside ? gameEffectMask(THREE, renderer as unknown as MaskRenderer, model, aside, pass.exposed) : null;
    effectMask = mask;
    const smoothing = pass.composite ? gameTemporal(THREE, renderer as unknown as TemporalRenderer, shade.depth, aside, mask?.texture) : null;
    temporal = smoothing;
    if (smoothing) for (const { tag } of actors.values()) tag.layers.set(TAG_LAYER);
    lightByProbes(model.userData['environment'], shade);
    // After the fog and every other join: the water's shader takes the material's fog by pixel
    const settings = readGameWater(model.userData['environment']);
    const lake = settings ? gameWater(THREE, drawing.renderer as unknown as WaterRenderer, model, settings) : null;
    lake?.ready.catch((error: unknown) => log.warn('The water\'s pictures could not be read: it is drawn without its waves', error));
    const wet = lake && {
      waters: lake.waters,
      shade: (take?: () => void) => lake.without(() => shade.draw(view.scene, camera, undefined, take)),
      shadeFace: (from: InstanceType<Three['PerspectiveCamera']>, side: number) => lake.without(() => shade.draw(scene, from, side)),
      draw: () => lake.draw(view.scene, camera, { get color() { return pass.seen(); }, depth: shade.depth, width: pass.target.width, height: pass.target.height }),
    };
    water = wet;
    // As the sun's maps have always been drawn: without the water, which lets the light through
    for (const part of lake?.waters ?? []) part.castShadow = false;
    const ahead = depthFirst(THREE, drawing.renderer, model, new Set([...far.meshes, ...(lake?.waters ?? [])]));
    first = ahead;
    return () => {
      if (asJoined === known) asJoined = null;
      ahead?.dispose();
      if (first === ahead) first = null;
      lake?.dispose();
      if (water === wet) water = null;
      mapLights?.removeFromParent();
      shading?.csm.remove();
      shading?.csm.dispose();
      shading?.kept?.dispose();
      if (cascades === shading) cascades = null;
      far.dispose();
      shade.dispose();
      if (smoothing) {
        smoothing.dispose();
        mask?.dispose();
        if (effectMask === mask) effectMask = null;
        temporal = null;
        for (const { tag } of actors.values()) tag.layers.set(0);
      }
      if (occlusion === shade) occlusion = null;
    };
  };

  /** The map's baked light probes, when the court's file carries them: their light joins the contact shading's pass once they are unpacked. */
  const lightByProbes = (environment: unknown, shade: GameAo) => {
    const probes = readGameLightProbes(environment);
    if (!probes) return;
    unpacking = true;
    const unpacked = gameProbeUniforms(THREE, probes, replay.floor * metersPerFoot).then(uniforms => {
      if (!uniforms) {
        log.warn('The map\'s light probes are not as long as their count says: the court keeps the sky\'s light without them');
        return;
      }
      const lit = gameProbes(THREE, uniforms);
      // The court may have gone while they were unpacked
      if (occlusion === shade) {
        shade.light(lit);
        lighting?.bounced(uniforms);
      } else lit.dispose();
    }).catch((error: unknown) => log.warn('The map\'s light probes could not be read: the court keeps the sky\'s light without them', error)).finally(() => { unpacking = false; });
    coming.push(unpacked);
  };

  /** Every lit material in the scene, and the watched player's arms, takes the game's sky light (a Spartan may come after the court). */
  const lightBySky = (lit: NonNullable<typeof skyLit>, root: Object3D) => {
    withGameAmbient(THREE, root, lit.uniforms, lit.ready);
    withGameAmbient(THREE, firstPerson.scene, lit.uniforms, lit.ready);
  };

  /**
   * The game's sun casts shadows (its cascaded shadow maps): the court's solid pieces cast them and every piece takes
   * them, over a box as wide as the court and its walls around it, as deep as the sun is far beyond the court on both
   * sides, so a tall piece out along the sun's way still shades the floor. See-through pieces (the light bridges, glass)
   * cast none.
   */
  const castShadows = (model: Object3D, sun: InstanceType<Three['DirectionalLight']>, middle: InstanceType<Three['Vector3']>): Cascades | null => {
    const shadowed = drawing.renderer as unknown as { shadowMap?: { enabled: boolean, type: number } };
    if (!shadowed.shadowMap) return null;
    shadowed.shadowMap.enabled = true;
    shadowed.shadowMap.type = THREE.PCFShadowMap;
    // Its light is the same from any distance: the cascades' lights shine the sun's way, in its color and strength,
    // and it stands in for them (in the arms' light) without shining itself
    sun.position.sub(middle).setLength(span * SHADOW_SUN_SPANS).add(middle);
    model.updateMatrixWorld(true);
    const toward = sun.target.getWorldPosition(new THREE.Vector3()).sub(sun.getWorldPosition(new THREE.Vector3())).normalize();
    const csm = new CSM({
      camera, parent: scene, cascades: SHADOW_CASCADES, maxFar: span * SHADOW_FAR_SPANS, mode: 'practical',
      shadowMapSize: SHADOW_MAP_SIZE, lightDirection: toward, lightIntensity: sun.intensity,
      lightMargin: span * SHADOW_SUN_SPANS, lightFar: span * SHADOW_SUN_SPANS * 2,
    });
    if (reversed) {
      // Its corners of the view are where the depth is 1 and 0, not -1 and 1: three.js's cascades are not told
      Object.assign(csm.mainFrustum, { zNear: 1, zFar: 0 });
      csm.updateFrustums();
    }
    for (const light of csm.lights) {
      light.color.copy(sun.color);
      light.shadow.normalBias = 0.05;
      light.shadow.bias = -SHADOW_BIAS_TEXELS * texelOf(light.shadow) / (light.shadow.camera.far - light.shadow.camera.near);
      castHidden(light);
    }
    sun.visible = false;
    model.traverse(part => {
      const mesh = part as Mesh;
      if (!mesh.isMesh) return;
      const materials = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      mesh.castShadow = materials.every(m => !m.transparent);
      mesh.receiveShadow = true;
    });
    try {
      castShadowMeshes(THREE, model);
    } catch (error) {
      log.warn('The court\'s shadow meshes could not be read: its pieces cast their own shadows', error);
    }
    const kept = canKeepShadows(drawing.renderer) ? keepShadows(THREE, drawing.renderer, csm, scene, camera) : null;
    const made: Cascades = { csm, kept, ready: new WeakSet(), sun };
    receiveCascades(made, model);
    return made;
  };

  /**
   * A phone's shadows of the game's sun: one map over the court and what stands round it, drawn once, of the court alone.
   * Every frame reads it; none draws it again. Gives what takes it away.
   */
  const shadeOnce = (model: Object3D, sun: InstanceType<Three['DirectionalLight']>, middle: InstanceType<Three['Vector3']>): (() => void) => {
    const shadows = (drawing.renderer as unknown as { shadowMap?: { enabled: boolean, type: number, autoUpdate: boolean } }).shadowMap;
    if (!shadows) return () => undefined;
    Object.assign(shadows, { enabled: true, type: THREE.PCFShadowMap, autoUpdate: false });
    shadowDue = true;
    const half = span * PHONE_SHADOW_SPANS, away = span * SHADOW_SUN_SPANS;
    sun.position.sub(middle).setLength(away).add(middle);
    sun.castShadow = true;
    sun.shadow.mapSize.set(SHADOW_MAP_SIZE, SHADOW_MAP_SIZE);
    Object.assign(sun.shadow.camera, { left: -half, right: half, top: half, bottom: -half, near: 1, far: away * 2 });
    sun.shadow.camera.updateProjectionMatrix();
    const texel = 2 * half / SHADOW_MAP_SIZE;
    phoneLakes(THREE, model);
    sun.shadow.normalBias = 0.05;
    sun.shadow.bias = -SHADOW_BIAS_TEXELS * texel / (away * 2);
    model.traverse(part => {
      const mesh = part as Mesh;
      if (!mesh.isMesh) return;
      mesh.castShadow = [mesh.material].flat().every(m => !m.transparent);
      mesh.receiveShadow = true;
    });
    return () => {
      shadowDue = false;
      sun.castShadow = false;
      sun.shadow.dispose();
      shadows.autoUpdate = true;
    };
  };

  /**
   * Every lit material in the scene takes the cascades' shadows (a Spartan's too, which may come after the court): the
   * cascades' part of its shader joined to what its own does (a coating's), and named in its program cache key.
   */
  const receiveCascades = (made: Cascades, root: Object3D = scene) => {
    root.traverse(part => {
      const mesh = part as Mesh;
      if (!mesh.isMesh) return;
      for (const material of Array.isArray(mesh.material) ? mesh.material : [mesh.material]) {
        if (made.ready.has(material) || (material as { isShaderMaterial?: boolean }).isShaderMaterial) continue;
        made.ready.add(material);
        const own = material.onBeforeCompile;
        made.csm.setupMaterial(material);
        const theirs = material.onBeforeCompile;
        material.onBeforeCompile = own;
        joinShader(material, CASCADES_PATCH, theirs);
      }
    });
  };

  /** Lights the real court and its sky: as its file says, or as they always were. */
  const lightCourt = (model: Object3D): void => {
    // It comes in its own colors. A sun from one side, so its walls and floor read apart; the level's own light and
    // sky when its file carries them (the maps' are the level template's placeholder probe: a dusk, a low orange sun)
    const environment = readEnvironment(model.userData['environment']);
    // The sun goes in the model, which stands lowered so its floor is the scene's 0: the court's middle in the model's
    // own axes, or the shadow camera would be centered that far under the court and shade none of it
    const middle = center.clone().sub(model.position);
    const sun = new THREE.DirectionalLight(0xffffff, 0.9);
    sun.position.set(middle.x + span * 0.4, middle.y + span, middle.z + span * 0.7);
    if (environment?.sun) {
      sun.color.copy(linear(THREE, environment.sun.color ?? [1, 1, 1]));
      sun.intensity = sunIntensity(environment.sun.intensity);
      sun.position.copy(sunDirection(THREE, environment.sun.direction).multiplyScalar(span * SUN_DISTANCE_SPANS)).add(middle);
    }
    sun.target.position.copy(middle);
    model.add(sun, sun.target);
    // The hemisphere light and the background, as the level says or as they always were
    plainLook();
    courtSun = sun;
    if (gameSky(model, sun, middle)) return;
    if (environment?.horizon && environment.zenith) {
      hemisphere.color.lerp(linear(THREE, environment.horizon), SKY_TINT);
      const texture = skyBackground(THREE, environment.zenith, environment.horizon);
      sky = texture;
      scene.background = texture;
    }
    if (environment?.ambient) hemisphere.groundColor.lerp(linear(THREE, environment.ambient), GROUND_TINT);
  };

  /** Puts a player where they are at a moment, posed for what they do. Whether the game's clips posed them. */
  const stand = (actor: Actor, moment: PlayerMoment, back: boolean): boolean => {
    byHand.off(actor.player.id);
    actor.pitch = moment.pitch;
    actor.group.position.set(...toScene(replay, moment.x, moment.y, moment.z, realCourt !== null && !before));
    face(actor.group, moment, back);
    const posed = animate(actor, moment);
    if (!posed) swing(actor, moment);
    return posed;
  };
  const fallen = fallenBodies(THREE, replay, metersPerFoot, (id, moment) => { stand(actors.get(id)!, moment, true); }, calm, () => (sets.size > 0 ? deaths : null));

  /** Poses a Spartan the game's clips could not: its legs swung as it goes, the hands holding what the film says (the stance would show what the model's owner picked). */
  const swing = (actor: Actor, moment: PlayerMoment) => {
    if (actor.mixer && hold(actor, actor.mixer, heldClassOf(moment.weapon, moment.hasBall))) actor.mixer.update(0);
    if (actor.rig) pose(actor.rig, gaitAt(moment.walked, moment.speed, moment.swing));
  };

  /** Keeps the following camera on a player as they go. */
  const keepOn = (id: number, actor: Actor) => {
    if (mode === 'follow' && followed === id) shift(actor.group.position.clone().add(new THREE.Vector3(0, figureHeight * 0.6, 0)).sub(controls.target));
  };
  /** Shows the name over a player who lives, but not before a camera on their own head. */
  const showTag = (id: number) => {
    const tag = actors.get(id)?.tag;
    if (tag) tag.visible = named && !(worn(mode) && followed === id);
  };
  /** Shows a player who lives as they are at a moment. */
  const showLiving = (id: number, actor: Actor, moment: PlayerMoment): boolean => {
    fallen.rise(id);
    actor.stowed?.wear(true);
    const posed = stand(actor, moment, !alive.has(id));
    if (actor.posable) byHand.on(id, actor.posable, shownAt * replay.tickRate);
    // Through their own eyes a player is not seen
    actor.group.visible = !unseen(id);
    actor.ring.visible = named;
    showTag(id);
    actor.carrier.visible = named && moment.hasBall;
    if (moment.hasBall) carry(actor, posed);
    keepOn(id, actor);
    return true;
  };
  /** Shows the body of a player who died lately. False when there is none. */
  const showDead = (id: number, actor: Actor, tick: number): boolean => {
    const death = deathAt(replay, actor.player, tick);
    if (!death || !fallen.show(id, actor, death, tick)) return false;
    actor.stowed?.wear(false);
    actor.group.visible = true;
    actor.ring.visible = actor.tag.visible = actor.carrier.visible = false;
    keepOn(id, actor);
    return true;
  };

  /** The arms' pose of the player looked through, placed where show() put them: none unless the one watched is alive now. */
  const watchedPose = (now: ReadonlyMap<number, PlayerMoment>): FirstPersonPose | null => {
    const watched = mode === 'first' && followed !== null ? now.get(followed) : undefined;
    const eyes = watched && actors.get(watched.player.id)?.group;
    return watched && eyes ? firstPersonPoseOf(watched, eyes.position.toArray(), eyes.rotation.y) : null;
  };

  /** Stands the camera where a view the visitor turns starts from: above the court, at its side, or by whoever is followed. */
  const standBy = (next: CameraMode, player: number | null) => {
    if (next === 'top') {
      // Straight down on the whole court, its length across the view
      controls.target.copy(center);
      camera.position.set(center.x, span * 1.15, center.z + 0.01);
    } else if (next === 'orbit') {
      controls.target.copy(center);
      fromTheSide();
    } else {
      // Close behind and above whoever is followed (show() then keeps the camera on them)
      const [up, away] = player !== null && actors.get(player)?.model ? followSpartan : followFigure;
      camera.position.copy(controls.target).add(new THREE.Vector3(0, up, away));
    }
  };

  /** Another camera, or another player to be with. */
  const look = (next: CameraMode, player: number | null) => {
    const changed = next !== mode;
    if (changed || player !== followed) snap = true;
    const direction = camera.getWorldDirection(aim);
    // Out of their eyes: a player who is down is seen from outside already
    if (changed) leaving = next === 'free' && mode === 'first' && followed !== null && alive.has(followed) ? followed : null;
    mode = next;
    followed = player;
    controls.enableRotate = next !== 'top';
    // Flown freely or riding with a player, the camera is not the orbit controls' to move
    controls.enabled = next !== 'free' && !rides(next);
    for (const [id, actor] of actors) actor.group.visible = onCourt.has(id) && !(unseen(id) && alive.has(id));
    for (const id of alive) showTag(id);
    if (!changed) return;
    if (next === 'free') {
      // From where the camera is, looking as it looks and as wide
      flight?.aim(direction.toArray());
      return;
    }
    camera.fov = within(next) ? eyeFieldOfView(camera.aspect) : viewAngle;
    camera.updateProjectionMatrix();
    if (rides(next)) return;
    standBy(next, player);
  };
  const api: ReplayScene = {
    flight(next) {
      flight = next;
    },
    shot() {
      const way = camera.getWorldDirection(aim);
      return { position: camera.position.toArray(), target: camera.position.clone().add(way).toArray(), view: camera.fov };
    },
    film(shot) {
      filmed = shot !== null;
      if (shot) {
        // The free camera from now on, whichever it was: nobody else has it in the frame after
        look('free', followed);
        camera.position.set(...shot.position);
        camera.lookAt(...shot.target);
        if (shot.view) {
          camera.fov = shot.view;
          camera.updateProjectionMatrix();
        }
      } else if (mode === 'free') {
        // The flight goes on from here, looking as it looks
        flight?.aim(camera.getWorldDirection(aim).toArray());
      }
    },
    steps(player) {
      const moment = shown?.[0].find(m => m.player.id === player);
      if (!moment) return null;
      const found = clipsFor(weaponClassOf(moment.weapon, moment.hasBall));
      if (found) return mover.steps(moment, ...found);
      return moment.height > 0 || moment.speed < STEPS_FROM ? null : Math.floor((moment.walked / strideFeet) * 2);
    },
    down: player => fallen.down(player),
    drawUnseen(on) {
      unseenToo = on;
      if (!disposed) draw();
    },
    onDrawn(drawn) {
      told = drawn;
    },
    score(now) {
      scores = [...now];
      scoreboard?.show(scores);
    },
    show(moments, looseBall, tick) {
      shown = [moments, looseBall, tick];
      const before = shownAt;
      shownAt = tick === undefined ? moments[0]?.seconds ?? shownAt : tick / replay.tickRate;
      if (Math.abs(shownAt - before) > SEEK_SECONDS) drawingScale.pause();
      const now = new Map(moments.map(m => [m.player.id, m]));
      let carrier: Actor | null = null;
      onCourt = new Set();
      for (const [id, actor] of actors) {
        const moment = now.get(id);
        const seen = moment ? showLiving(id, actor, moment) : showDead(id, actor, shownAt * replay.tickRate);
        if (moment?.hasBall) carrier = actor;
        if (!seen) actor.group.visible = false;
        else onCourt.add(id);
      }
      alive = new Set(now.keys());
      firstPersonPose = watchedPose(now);
      showGoals(false);
      hammerBlasts?.show(blastsAt(replay, shownAt * replay.tickRate, hammerBlasts.lifespan), at => toScene(replay, at.x, at.y, at.z, true));
      showBall(carrier, looseBall);
    },
    look,
    async spartan(player, url) {
      const actor = actors.get(player);
      if (!actor) return false;
      arriving++;
      try {
        const gltf = await loadModel(url);
        const stance = gltf.animations.find(c => c.name === 'stance') ?? gltf.animations.find(c => c.name === 'neutral');
        // Read before the blades are given their shader: a blade is known by its first material
        const weapons = weaponNodes(gltf.scene);
        for (const weapon of weapons) measureWeapon(THREE, weapon);
        const holds = weapons.length > 0 ? { hammer: null, sword: null, none: null } : heldClips(THREE, gltf.scene, gltf.animations);
        await applyEnergySwords(THREE, gltf.scene, i => gltf.parser.getDependency('texture', i), log, blades);
        if (!onPhone()) await applyInfiniteCoatings(THREE, gltf.scene, sharedTextures(gltf.parser), log, drawing.anisotropy);
        const model = gltf.scene;
        if (!disposed) await shrinkTextures(THREE, model, spartanTextureHere(), log);
        keepInView(THREE, model);
        await joinCoatedParts(THREE, model, () => disposed, coatings);
        if (disposed) {
          releaseModel(THREE, scene, model);
          return false;
        }
        // Standing as posed in its stance (still: a replay moves it about, it does not act yet), feet on the floor
        const mixer = new THREE.AnimationMixer(model);
        let standing: AnimationAction | null = null;
        if (stance) {
          // Its body only: what is in the hands is the film's to say (the stance shows what its owner picked)
          standing = mixer.clipAction(bodyOnly(THREE, stance));
          standing.play();
          mixer.update(0);
        }
        // Where its own origin is (under its hips), not at the middle of its box: a hammer held out to one side would
        // push the Spartan off the spot the film has them on
        model.position.set(0, -boundsOf(THREE, model).min.y, 0);
        partSkinned(model);
        // Before what makes its shadow and outline of the parts it has
        const stowed = stowWeapons(THREE, model, weapons);
        wearThruster(THREE, model, thruster);
        castsMoving(model);
        joinShapes(THREE, model);
        const glow = teamGlow(THREE, model, actor.color);
        await atCard(() => makeShaders(model));
        if (disposed) {
          releaseModel(THREE, scene, model);
          return false;
        }
        fallen.forget(player);
        byHand.forget(player);
        if (actor.model) {
          // An older render of theirs gives way (it hangs on their group, not the scene)
          crowd?.give(actor.model);
          actor.group.remove(actor.model);
          releaseModel(THREE, scene, actor.model);
        }
        actor.group.add(model);
        actor.model = model;
        actor.rig = rigOf(model);
        actor.body = bodyBones(model);
        actor.posable = posedBones(model);
        actor.worn = undefined;
        actor.mixer = mixer;
        actor.bones = actor.pose = null;
        actor.stance = standing;
        actor.holds = holds;
        actor.weapons = weapons;
        actor.stowed = stowed;
        showWeapon(weapons, 'none');
        actor.held = null;
        actor.holding = null;
        actor.grip = model.getObjectByName(gripBone) ?? null;
        actor.figure.visible = false;
        actor.glow = glow;
        actor.glow.show(outlinesOn);
        showAgain();
        return true;
      } catch (error) {
        log.warn('A Spartan could not be shown in the replay', { url, error: String(error) });
        return false;
      } finally {
        arriving--;
        crowdSoon();
      }
    },
    async arms(player, url) {
      const shownNow = await firstPerson.arms(player, url);
      if (shownNow) showAgain();
      return shownNow;
    },
    async firstPersonAnimations(weapon, url) {
      const read = await firstPerson.clips(weapon, url);
      if (read) showAgain();
      return read;
    },
    async animations(weapon, url) {
      try {
        const gltf = await loader.loadAsync(url);
        if (disposed) return false;
        const clips = new Map<string, AnimationClip>();
        const facts = new Map<string, ClipFacts>();
        const poses = new Map<string, PoseFacts>();
        // What the file says of each clip is beside it in the file (its "extras"), in the clips' own order
        const { animations: described, scenes } = gltf.parser.json as { animations: { extras?: ClipExtras }[], scenes: { extras?: { ragdoll?: Ragdoll } }[] };
        const recorded = new Map<string, Omit<RecordedDeath, 'clip'>>();
        gltf.animations.forEach((clip, index) => {
          const { layer, speed, aims, ragdoll, drops } = described[index].extras ?? {};
          clips.set(clip.name, clip);
          poses.set(clip.name, { adds: layer === 'overlay', aims: aims ?? null });
          if (ragdoll !== undefined) recorded.set(clip.name, { ragdoll, drops: drops ?? ragdoll });
          else if (layer !== 'overlay') facts.set(clip.name, { duration: clip.duration, speed: typeof speed === 'number' ? speed : 0, replacement: layer === 'replacement' });
        });
        if (clips.size === 0) return false;
        readPoses(library, gltf.scene, clips, poses);
        // What was worked out without these is worked out again
        poser = spartanPoser(library);
        if (weapon === 'shared') {
          const ragdoll = scenes[0]?.extras?.ragdoll;
          if (ragdoll) deaths = { bones: library.bones!, ragdoll, recorded: new Map([...recorded].map(([name, told]) => [name, { ...told, clip: library.clips.get(name)! }])) };
        } else {
          const falls = footfallsOf(THREE, gltf.scene, clips, facts);
          for (const [name, fall] of falls) facts.get(name)!.middle = fall.middle;
          sets.set(weapon, { facts, falls });
        }
        // Whoever fell before these came fell from another pose
        fallen.forget();
        showAgain();
        return true;
      } catch (error) {
        log.warn('The Spartans\' clips could not be read', { url, error: String(error) });
        return false;
      }
    },
    async ballModel(url) {
      try {
        const model = (await loadModel(url)).scene;
        const real = model.getObjectByName('ball');
        model.updateMatrixWorld(true);
        // The model's node is the ball: sized to the real one whatever unit the file scales it from (the game's 3.048), and centered
        const box = real ? new THREE.Box3().setFromObject(real) : null;
        const size = box?.getSize(new THREE.Vector3());
        const biggest = size ? Math.max(size.x, size.y, size.z) : 0;
        if (disposed || !box || biggest <= 0) {
          releaseModel(THREE, scene, model);
          if (!disposed) log.warn('The game\'s ball model has no ball in it', { url });
          return false;
        }
        // Named apart, so that the ball's own group is the one found by the name `ball`
        real!.name = 'ball-model';
        model.position.sub(box.getCenter(new THREE.Vector3()));
        const pivot = new THREE.Group();
        pivot.name = 'ball-pivot';
        pivot.scale.setScalar(ballDiameter / biggest);
        pivot.add(model);
        castsMoving(pivot);
        // Made before it is seen, as a Spartan's are: one that joins a scene in play has its shaders made as it is drawn, and the page stands still for each
        await atCard(async () => {
          await makeShaders(pivot);
          // It is in the hands of the player looked through too
          await makeArmsShaders(pivot);
        });
        if (disposed) {
          releaseModel(THREE, scene, model);
          return false;
        }
        if (ballModel) {
          ball.remove(ballModel);
          releaseModel(THREE, scene, ballModel);
        }
        ball.add(pivot);
        ballModel = pivot;
        firstPerson.ballModel(pivot);
        ballRest = ballDiameter / 2;
        sphere.visible = false;
        ballLook.group.visible = true;
        showAgain();
        return true;
      } catch (error) {
        log.warn('The game\'s ball model could not be read', { url, error: String(error) });
        return false;
      }
    },
    async thruster(url) {
      try {
        const file = (await loadModel(url)).scene;
        thruster = disposed ? null : thrusterIn(file);
        if (thruster) thrusterFile = file as Group;
        else releaseModel(THREE, scene, file);
        return !!thruster;
      } catch (error) {
        log.warn('The Thruster could not be read: the Spartans are without', { url, error: String(error) });
        return false;
      }
    },
    async court(url, arrived) {
      const turn = nextCourt();
      try {
        const gltf = await loadModel(url, arrived);
        const model = gltf.scene;
        // Its coatings' pictures: the shaders are made while they are read
        const pictures: Promise<void>[] = [];
        if (!disposed && turn === courtTurn) await courtPictures(gltf, more => pictures.push(more));
        // Before the Spartans that wait: the plain court goes on until the one being made is
        const stands = await atCard(async () => {
          // Whoever had the card before puts what it made in the scene first: it is part of what plays on
          await aFrame();
          // The scene gone, or the plain court asked for while this one came
          if (disposed || turn !== courtTurn) {
            releaseModel(THREE, scene, model);
            return false;
          }
          // The model is the map as the film measures it, in meters; the scene's floor is at height 0
          model.name = 'real-court';
          model.position.y = -replay.floor * metersPerFoot;
          partSides(THREE, model);
          // The court stands still: its pieces' places are worked out once
          model.traverse(part => {
            part.updateMatrix();
            part.matrixAutoUpdate = false;
          });
          coming = [];
          try {
            before = realCourt ? null : plainAsItWas();
            lightCourt(model);
            model.updateMatrixWorld(true);
            ballStand = null;
            model.traverse(part => { if (!ballStand && part.name.startsWith('Ball_Stand')) ballStand = part.getWorldPosition(new THREE.Vector3()); });
            // What is see-through is never one of a set near the court; before the scoreboard looks for its segments among it
            const clear: Mesh[] = [];
            model.traverse(part => { if (mayBeSet(part) && (part.material as Material).transparent) clear.push(part); });
            clear.forEach(inSets);
            const board = gameScoreboard(model, model.userData['environment']);
            const { parts, sets } = gatherPieces(model, board);
            standing = parts;
            // (the others' are small, and soon made)
            const lakes = new Set([...(water?.waters ?? [])].flatMap(lake => (lake as Mesh).material));
            if (occlusion) sameLooks(THREE, model, material => lakes.has(material));
            const made = inBatches(model, board);
            exchangeCourt(model);
            scoreboard = board;
            board?.show(scores);
            scene.add(model);
            // What the court made of its pieces since it was lit (a far set drawn in one go) takes the shadows too
            if (cascades) receiveCascades(cascades);
            cascades?.kept?.changed();
            batched = made;
            copies = farCopies(THREE, model, sets, made?.batches);
            stillCourt = model;
            plain.visible = false;
            // Where the real floor is, a little off the middle (where the ball's stand is): the marks go just over it,
            // and the rings a little over the players' feet, which are on it
            const down = new THREE.Raycaster(new THREE.Vector3(center.x + length * 0.2, floorSearch, center.z + depth * 0.2), new THREE.Vector3(0, -1, 0));
            const heights = down.intersectObject(model, true).map(hit => hit.point.y).filter(y => Math.abs(y) < floorWithin);
            const floorAt = heights.length > 0 ? Math.max(...heights) : 0;
            await makeReady(turn, Promise.all(pictures), canBatch(renderer) ? made?.jobs(renderer) : undefined);
            // Another came, or this one went, while they were made: it was let go of with its scene
            if (disposed || turn !== courtTurn) return false;
            // With its first frame, not before: on the plain court the marks, the ball and the players have its floor
            for (const mark of lying) mark.part.position.y = mark.over + (mark.atFeet ? ringLift : floorAt);
            showAgain();
            return true;
          } catch (error) {
            if (disposed || turn !== courtTurn) return false;
            // Half a court is none: the plain one again
            exchangeCourt(model);
            dropCourt();
            before = null;
            throw error;
          }
        }, true);
        if (!stands) return false;
        if (!courtLogged) log.info('The theater shows the real court', undefined, facts());
        courtLogged = true;
        return true;
      } catch (error) {
        log.warn('A court could not be shown in the replay', { url, error: String(error) });
        return false;
      }
    },
    plainCourt() {
      nextCourt();
      dropCourt();
    },
    names(on) {
      named = on;
    },
    hideMap(on) {
      mapHidden = on;
    },
    light(light) {
      ownLight = light;
      if (!lighting) return;
      lighting.set(light);
      cascades?.kept?.changed();
      // A phone's one map of the sun's shadows is drawn once
      if (onPhone()) shadowDue = true;
      mirrorAgain();
    },
    handles(player) {
      const actor = actors.get(player);
      if (!actor?.posable || !alive.has(player)) return [];
      camera.updateMatrixWorld();
      return poseHandles.flatMap(({ handle }) => {
        const at = byHand.place(actor.posable!, handle, place).applyMatrix4(camera.matrixWorldInverse), ahead = at.z < 0;
        at.applyMatrix4(camera.projectionMatrix);
        return ahead && Math.abs(at.x) < 1 && Math.abs(at.y) < 1 ? [{ handle, x: (at.x + 1) / 2, y: (1 - at.y) / 2 }] : [];
      });
    },
    bend(player, handle, across, down, turns) {
      const actor = actors.get(player);
      if (!actor?.posable || !alive.has(player)) return;
      camera.updateMatrixWorld();
      const side = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 0), up = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 1);
      const away = -byHand.place(actor.posable, handle, met).applyMatrix4(camera.matrixWorldInverse).z;
      // What a pixel is, that far from the camera
      const pixel = 2 * Math.max(away, 0) * Math.tan(camera.fov * Math.PI / 360) / Math.max(canvas.clientHeight, 1);
      const by = new THREE.Vector3().addScaledVector(side, across * pixel).addScaledVector(up, -down * pixel);
      byHand.drag(player, actor.posable, shownAt * replay.tickRate, handle, { by, across, down, side, turns });
      if (shown?.[0].some(moment => moment.player.id === player && moment.hasBall)) carry(actor, true);
    },
    posed: player => byHand.has(player, shownAt * replay.tickRate),
    unpose(player) {
      if (player === undefined) byHand.clear();
      else byHand.clear(player, shownAt * replay.tickRate);
      showAgain();
    },
    outlines(on) {
      outlinesOn = on;
      for (const actor of actors.values()) actor.glow?.show(on);
      crowd?.outlines(on);
    },
    dispose() {
      disposed = true;
      overtaken();
      canvas.removeEventListener('webglcontextlost', onLost);
      renderer.setAnimationLoop(null);
      resizer.disconnect();
      watcher.disconnect();
      controls.dispose();
      card?.dispose();
      clearTimeout(crowdDue);
      crowd?.open();
      for (const actor of actors.values()) if (actor.model) releaseModel(THREE, scene, actor.model);
      if (realCourt) releaseModel(THREE, scene, realCourt);
      if (ballModel) releaseModel(THREE, scene, ballModel);
      if (thrusterFile) releaseModel(THREE, scene, thrusterFile);
      sky?.dispose();
      firstPerson.dispose();
      filter.dispose();
      for (const thing of owned) thing.dispose();
      // The WebGL context goes back now (its loss no longer listened for, so not reported)
      drawing.dispose();
    },
  };
  /** The frames say nothing of the graphics card meanwhile. */
  const whileLoading = async (load: () => Promise<boolean>) => {
    loading++;
    try {
      return await load();
    } finally {
      loading--;
    }
  };
  return {
    ...api,
    spartan: (player, url) => whileLoading(() => api.spartan(player, url)),
    animations: (weapon, url) => whileLoading(() => api.animations(weapon, url)),
    arms: (player, url) => whileLoading(() => api.arms(player, url)),
    firstPersonAnimations: (weapon, url) => whileLoading(() => api.firstPersonAnimations(weapon, url)),
    ballModel: url => whileLoading(() => api.ballModel(url)),
    thruster: url => whileLoading(() => api.thruster(url)),
    court: (url, arrived) => whileLoading(() => api.court(url, arrived)),
  };
};

/** A Spartan's team marking, which can be shown or hidden (the outline shells' visibility, or the tint put on and given back). */
export interface Glow { show(on: boolean): void }

/**
 * Has a material draw what wears it from behind, a little larger: `moved` and `placed` are the matrices that take a corner to
 * the world and to the camera (a crowd's are its bones').
 */
function outlineLook(THREE: Three, look: Material, moved = 'modelMatrix', placed = 'modelViewMatrix'): Material {
  look.side = THREE.BackSide;
  look.onBeforeCompile = shader => {
    shader.vertexShader = shader.vertexShader.replace('#include <begin_vertex>', `#include <begin_vertex>\n  float grown = max(length((${moved} * vec4(normalize(normal), 0.0)).xyz), 1e-6);\n  float away = length((${placed} * vec4(position, 1.0)).xyz);\n  transformed += normalize(normal) * ${outlineWidth.toFixed(4)} / grown * clamp(away / ${outlineNear.toFixed(1)}, 1.0, ${outlineWidest.toFixed(1)});`)
      .replace('#include <project_vertex>', `#include <project_vertex>\n  vec4 behind = projectionMatrix * (mvPosition - vec4(0.0, 0.0, ${outlineBehind.toFixed(2)}, 0.0));\n  gl_Position.z = behind.z / behind.w * gl_Position.w;`);
  };
  look.customProgramCacheKey = () => `outline|${moved}`;
  return look;
}

/** The outline of many Spartans at once (replayCrowd.ts), each corner in its team's color. */
const crowdOutline = (THREE: Three) => outlineLook(THREE, new THREE.MeshBasicMaterial({ vertexColors: true }), 'boneMatX', 'viewMatrix * boneMatX');

/**
 * Marks a Spartan as its team's, as the game does: an outline in the team's color around the armor (the armor drawn
 * again from behind, a little larger, in that color alone), as wide on a weapon as on the armor, which moves with it. One in many pieces is tinted instead.
 */
export function teamGlow(THREE: Three, model: Object3D, color: string): Glow {
  const pieces: Mesh[] = [];
  model.traverse(part => {
    if ((part as Mesh).isMesh && !isShape(part)) pieces.push(part as Mesh);
  });
  if (pieces.length > outlinePieces) {
    // What each material had, to give back when the outline is turned off
    const tinted: { lit: InstanceType<Three['MeshStandardMaterial']>, emissive: InstanceType<Three['Color']>, intensity: number }[] = [];
    for (const lit of pieces.flatMap(piece => piece.material) as InstanceType<Three['MeshStandardMaterial']>[]) {
      // What already glows by a picture of its own (lights, a visor) keeps it
      if (!lit.emissive || lit.emissiveMap) continue;
      tinted.push({ lit, emissive: lit.emissive.clone(), intensity: lit.emissiveIntensity });
    }
    const tint = (on: boolean) => {
      for (const { lit, emissive, intensity } of tinted) {
        if (on) lit.emissive.set(color);
        else lit.emissive.copy(emissive);
        lit.emissiveIntensity = on ? tintStrength : intensity;
      }
    };
    tint(true);
    return { show: tint };
  }
  const shells: Mesh[] = [];
  // One for what bones move and one for the rest: three.js works a shared one's shader out again at each turn
  const [still, moved] = [0, 1].map(() => outlineLook(THREE, new THREE.MeshBasicMaterial({ color })));
  // What is seen through (an energy sword's blade) has none: its shell, the back of a bare sheet, would show through it as solid color
  // Parts of one shape have one, of the shape
  const outlined = new Set(pieces.filter(p => ![p.material].flat().some(material => material.transparent)).map(p => shapeOf(p) ?? p));
  for (const piece of outlined) {
    const skinned = piece as SkinnedMesh;
    let shell: Mesh;
    if (skinned.isSkinnedMesh) {
      const bound = new THREE.SkinnedMesh(piece.geometry, moved);
      bound.bind(skinned.skeleton, skinned.bindMatrix);
      shell = bound;
    } else {
      shell = new THREE.Mesh(piece.geometry, still);
    }
    shell.name = 'team-glow';
    // Its piece's child: it moves, and hides, with it. Drawn wherever the armor may be, as the armor is
    shell.frustumCulled = false;
    piece.add(shell);
    shells.push(shell);
  }
  return { show: on => { for (const shell of shells) shell.visible = on; } };
}

/** A player's name above their head, always facing the camera. */
function nameTag(THREE: Three, name: string, color: string, colors: HudColors, keep: <T extends { dispose(): void }>(thing: T) => T): Object3D {
  const canvas = document.createElement('canvas');
  canvas.width = 512;
  canvas.height = 96;
  const ctx = canvas.getContext('2d');
  if (ctx) {
    ctx.font = `600 56px ${colors.font}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.lineWidth = 8;
    ctx.strokeStyle = colors.surface;
    ctx.strokeText(name, 256, 48, 496);
    // In their team's color: who is on which side reads from the names alone
    ctx.fillStyle = color;
    ctx.fillText(name, 256, 48, 496);
  }
  const texture = keep(new THREE.CanvasTexture(canvas));
  // The same size on screen however far the camera is: a name can be read from across the court
  const sprite = new THREE.Sprite(keep(new THREE.SpriteMaterial({ map: texture, depthTest: false, transparent: true, sizeAttenuation: false })));
  sprite.name = 'name-tag';
  sprite.scale.set(0.16, 0.03, 1);
  sprite.position.y = figureHeight + 0.55;
  return sprite;
}

export const REPLAY_SCENE = new InjectionToken<ReplaySceneFactory>('REPLAY_SCENE', {
  providedIn: 'root',
  factory: (): ReplaySceneFactory => {
    const log = inject(AppLog);
    return (canvas, replay, court, colors, lost) => createReplayScene(canvas, replay, court, colors, lost, log);
  },
});
