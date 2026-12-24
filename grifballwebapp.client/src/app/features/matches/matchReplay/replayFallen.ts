/**
 * The dead of a replay: each player's body from their death until they live again, thrown by what killed them, lying
 * where it came to rest. A death's fall is worked out once, from the pose and speed they died with, and kept, so that
 * any moment of it is shown at once whichever way the replay gets there.
 */
import { asPosed, BodyBones } from './replayBody';
import { Blow, blowOf, Death } from './replayDeath';
import { FallingBody, fallingBody, goingBy, HeldPose, heldPose, holdPose, jointsOf } from './replayFall';
import { momentsAt, PlayerMoment, Replay } from './replayFile';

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
interface Laid { body: FallingBody, held: HeldPose[], yaw: number, moment: PlayerMoment }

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
export function fallenBodies(THREE: Three, replay: Replay, metersPerFoot: number, pose: (id: number, moment: PlayerMoment) => void, calm: boolean) {
  const falls = new Map<string, Laid | null>();
  /** Who lies now, by which fall, and how their clips held the model before it. */
  const lying = new Map<number, { laid: Laid, before: HeldPose[] }>();
  const { minX, minY, maxX, maxY } = replay.bounds;
  const walls = [minX * metersPerFoot - wallsBeyond, -maxY * metersPerFoot - wallsBeyond, maxX * metersPerFoot + wallsBeyond, -minY * metersPerFoot + wallsBeyond] as const;

  const rise = (id: number) => {
    const was = lying.get(id);
    if (!was) return;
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
      body: fallingBody(THREE, model, { at, going, floor: feet < -pitFrom ? feet : Math.max(0, Math.min(feet, 0)), walls }, who.weapons.find(weapon => weapon.visible) ?? null),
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
        lying.set(id, { laid, before });
        holdPose(laid.held);
      }
      const seconds = (tick - death.tick) / replay.tickRate;
      const [x, , z] = laid.body.fall.at(seconds);
      who.group.position.set(x, 0, z);
      who.group.rotation.y = laid.yaw;
      laid.body.pose(seconds);
      return true;
    },
    /** Gives a player's model back to its clips. */
    rise,
    /** How a player who lies was as they died. */
    died: (id: number): PlayerMoment | null => lying.get(id)?.laid.moment ?? null,
    /** Forgets the falls of one player (their model has changed), or of all (the clips have). */
    forget(id?: number): void {
      for (const lies of id === undefined ? [...lying.keys()] : [id]) rise(lies);
      for (const key of [...falls.keys()]) if (id === undefined || key.startsWith(`${id}:`)) falls.delete(key);
    },
  };
}
