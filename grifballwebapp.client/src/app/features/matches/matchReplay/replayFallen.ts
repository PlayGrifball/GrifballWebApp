/**
 * The dead of a replay: each player's body from their death until they live again, thrown by what killed them, lying
 * where it came to rest. A death's fall is worked out once, from the pose and speed they died with, and kept, so that
 * any moment of it is shown at once whichever way the replay gets there.
 */
import { asPosed, BodyBones } from './replayBody';
import { Blow, blowOf, Death, struckFrom } from './replayDeath';
import { DeathLibrary, DyingBody, dyingBody } from './replayDying';
import { FallingBody, fallingBody, goingBy, HeldPose, heldPose, holdPose, jointsOf } from './replayFall';
import { momentsAt, PlayerMoment, Replay, ReplayLife } from './replayFile';

type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;

/** A Spartan that can fall: its place in the scene (facing its own yaw), its model there, the bones changed after its clips, and the weapons it can hold. */
export interface Faller {
  group: Object3D,
  model: Object3D | null,
  body: BodyBones | null,
  weapons: readonly Object3D[],
}

/** A fall worked out: the body, how the model was held and faced as it began. */
interface Laid { body: FallingBody | null, dying: DyingBody | null, held: HeldPose[], yaw: number, moment: PlayerMoment }

/** How fast a life ended, in meters a second along the scene's axes, by its last two places: a blow that threw them is in it already, and the smoothed motion would have lost it. */
export function lastSpeed(life: ReplayLife, tickRate: number, metersPerFoot: number): [number, number, number] {
  const last = life.t.length - 1;
  const seconds = last > 0 ? (life.t[last] - life.t[last - 1]) / tickRate : 0;
  if (seconds <= 0 || seconds > 0.25) return [0, 0, 0];
  const over = (column: ArrayLike<number>) => ((column[last] - column[last - 1]) * metersPerFoot) / seconds;
  return [over(life.x), over(life.above), -over(life.y)];
}

/** How long a life had been off the floor as it ended, in seconds. */
export function lastAloft(life: ReplayLife, tickRate: number, metersPerFoot: number): number {
  let i = life.t.length - 1;
  const end = life.t[i];
  while (i >= 0 && life.above[i] * metersPerFoot > aloftFrom) i--;
  return (end - life.t[Math.min(i + 1, life.t.length - 1)]) / tickRate;
}
/** Higher than this over the floor (meters), a player is in the air. */
const aloftFrom = 0.12;

/** What a Spartan wears that comes off as they die, by its node's name: the armor ability. */
const comesOff = ['thruster'];
/**
 * Seconds after a death from which on it is gone. MEASURED on three films: every body that dies drops it at that very tick
 * (919 of 919), and it is taken away one to six ticks later (235 of 240 in one of them): none lies on the floor.
 */
const goneAfter = 0.1;
/** Lower than this over the floor (meters), a body's hips have come down: standing they are 1.1 up, lying 0.2. A body that has lies until they are higher than the second again: it bounces a little. */
const downUnder = 0.4;
const upOver = 0.8;
/** The most falls kept: a round's worth of deaths. */
const keptMost = 32;
/** The ticks between the two poses a dying player's speed is read from: the film's own. */
const between = 3;
/** The walls stand this far outside where anyone ever was (meters): a player's own half width, less than the armor about the joints. */
const wallsBeyond = 0.3;
/** Lower than this under the court's floor (meters), one died in a pit, whose floor is where they stood. */
const pitFrom = 1;

/**
 * The bodies of a replay's dead. `pose` puts a Spartan as it was at a moment of its life (place, facing, clips, what it
 * holds). With `calm` (who asked for reduced motion), nobody is thrown: they sink down where they died.
 */
export function fallenBodies(THREE: Three, replay: Replay, metersPerFoot: number, pose: (id: number, moment: PlayerMoment) => void, calm: boolean, library: () => DeathLibrary | null = () => null) {
  const falls = new Map<string, Laid | null>();
  /** Who lies now, by which fall, and how their clips held the model before it. */
  const lying = new Map<number, { who: Faller, laid: Laid, before: HeldPose[], loose: Object3D[], down: boolean }>();
  const hips = new THREE.Vector3();
  const { minX, minY, maxX, maxY } = replay.bounds;
  const walls = [minX * metersPerFoot - wallsBeyond, -maxY * metersPerFoot - wallsBeyond, maxX * metersPerFoot + wallsBeyond, -minY * metersPerFoot + wallsBeyond] as const;

  const rise = (id: number) => {
    const was = lying.get(id);
    if (!was) return;
    for (const thing of was.loose) thing.visible = true;
    holdPose(was.before);
    lying.delete(id);
  };

  /** Works a death's fall out from the last two poses of the life. */
  const lay = (id: number, who: Faller, death: Death): Laid | null => {
    const { life, player } = death;
    const { model, group } = who;
    const last = life.t[life.t.length - 1];
    const momentOf = (tick: number) => momentsAt(replay, tick).find(moment => moment.player === player);
    const [earlier, moment] = [momentOf(Math.max(life.t[0], last - between)), momentOf(last)];
    if (!model || !earlier || !moment) return null;
    const game = library();
    if (game) {
      const died = () => pose(id, moment);
      died();
      const [feet, yaw] = [group.position.y - moment.height * metersPerFoot, group.rotation.y];
      const dying = dyingBody(THREE, game, model, group, {
        blow: struckFrom(replay, death, metersPerFoot), between: (last - earlier.seconds * replay.tickRate) / replay.tickRate || 1, before: () => pose(id, earlier), died,
        speed: lastSpeed(life, replay.tickRate, metersPerFoot), aloft: lastAloft(life, replay.tickRate, metersPerFoot),
        floor: feet < -pitFrom ? feet : Math.min(feet, 0), walls, weapon: who.weapons.find(weapon => weapon.visible) ?? null, loose: comesOff.map(name => model.getObjectByName(name)).filter(thing => thing?.visible === true) as Object3D[], calm,
      });
      if (dying) return { body: null, dying, held: heldPose(model, who.weapons), yaw, moment };
    }
    pose(id, earlier);
    const before = jointsOf(THREE, model);
    pose(id, moment);
    const at = jointsOf(THREE, model);
    if (!before || !at) return null;
    const thrown = blowOf(replay, death, metersPerFoot);
    const blow: Blow = calm ? { push: [0, 0, 0], spin: [0, 0, 0] } : thrown;
    const going = goingBy(at, before, (last - earlier.seconds * replay.tickRate) / replay.tickRate || 1, blow);
    if (calm) going.fill(0);
    const feet = group.position.y - moment.height * metersPerFoot;
    return {
      dying: null, body: fallingBody(THREE, model, { at, going, floor: feet < -pitFrom ? feet : Math.max(0, Math.min(feet, 0)), walls }, who.weapons.find(weapon => weapon.visible) ?? null),
      held: heldPose(model, who.weapons), yaw: group.rotation.y, moment,
    };
  };

  return {
    /** Shows a player's body at a tick after their death. False when it cannot be (no model yet): nothing is changed then. */
    show(id: number, who: Faller, death: Death, tick: number): boolean {
      if (!who.model || !who.body) return false;
      const key = `${id}:${death.tick}`;
      let laid = falls.get(key);
      if (laid === undefined) {
        rise(id);
        laid = lay(id, who, death);
        falls.set(key, laid);
        if (falls.size > keptMost) falls.delete(falls.keys().next().value!);
      }
      if (!laid) return false;
      if (lying.get(id)?.laid !== laid) {
        rise(id);
        // The clips' own pose is put back when they live again, for the mixer writes only what its clips change
        asPosed(who.body);
        const before = heldPose(who.model, who.weapons);
        lying.set(id, { who, laid, before, loose: comesOff.flatMap(name => who.model!.getObjectByName(name) ?? []), down: false });
        holdPose(laid.held);
      }
      const seconds = (tick - death.tick) / replay.tickRate;
      who.group.rotation.y = laid.yaw;
      if (laid.body) {
        const [x, , z] = laid.body.fall.at(seconds);
        who.group.position.set(x, 0, z);
        laid.body.pose(seconds);
      } else laid.dying!.pose(seconds, who.group.position);
      for (const thing of lying.get(id)!.loose) thing.visible = seconds < goneAfter;
      return true;
    },
    /** Gives a player's model back to its clips. */
    rise,
    /** Where the body of a player who died lately has come down, in the scene; null while it still falls, and for the living. */
    down(id: number): readonly [number, number, number] | null {
      const body = lying.get(id), pelvis = body?.who.model?.getObjectByName('b_pelvis');
      if (!body || !pelvis) return null;
      const high = pelvis.getWorldPosition(hips).y - body.who.group.position.y;
      body.down = high < (body.down ? upOver : downUnder);
      return body.down ? [hips.x, hips.y, hips.z] : null;
    },
    /** How a player who lies was as they died. */
    died: (id: number): PlayerMoment | null => lying.get(id)?.laid.moment ?? null,
    /** Forgets the falls of one player (their model has changed), or of all (the clips have). */
    forget(id?: number): void {
      for (const lies of id === undefined ? [...lying.keys()] : [id]) rise(lies);
      for (const key of [...falls.keys()]) if (id === undefined || key.startsWith(`${id}:`)) falls.delete(key);
    },
  };
}
