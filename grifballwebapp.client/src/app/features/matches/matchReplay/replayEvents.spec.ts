import { beforeEvent, eventsOf, eventText, feedLine, GoalEvent, markAt, marksOf, ReplayEvent, stopFrom, stopsOf } from './replayEvents';
import { readReplay, ReplayFile } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

const names = ['Red Rampage', 'Blue Bombers'];
const read = (overrides: Partial<ReplayFile> = {}) => readReplay(sampleReplayFile(overrides));
/** A death of the player at each of these ticks. */
const deaths = (...ticks: number[]) => ticks.map(tick => ({ tick, victim: 1, killer: 0 }));

describe('feedLine', () => {
  it('has no killer for a death of one\'s own', () => {
    const replay = read();
    expect(feedLine(replay, { tick: 1, victim: 0, killer: 0 }).killer).toBeNull();
    expect(feedLine(replay, { tick: 1, victim: 0, killer: 1, weapon: 'Energy Sword' })).toEqual({ tick: 1, killer: replay.players[1], victim: replay.players[0], weapon: 'Energy Sword' });
  });

  it('calls the weapons as a viewer does: the ball, and in Grifball the hammer for a rifle nobody has there', () => {
    const weapons = (grifball: boolean) => ['Generic Ball', 'MA40 Assault Rifle', undefined].map(weapon => feedLine({ ...read(), grifball }, { tick: 1, victim: 0, killer: 1, weapon }).weapon);
    expect(weapons(true)).toEqual(['Ball', 'Gravity Hammer', null]);
    expect(weapons(false)).toEqual(['Ball', 'MA40 Assault Rifle', null]);
  });
});

describe('eventsOf', () => {
  it('has every goal with its scorer and the score after it, and every death by the team of who died, in order', () => {
    const events = eventsOf(read());

    expect(events.map(e => [e.kind, e.tick, e.team])).toEqual([['goal', 1100, 0], ['death', 1200, 1], ['death', 1700, 0]]);
    expect(events.map(e => eventText(e, names))).toEqual(['Ana scored for Red Rampage: 1–0', 'Ana killed Bo · Gravity Hammer', 'Ana died']);
  });

  it('names no scorer when nobody of the team had just had the ball, and marks no score that did not go up', () => {
    const score = { teams: [[1000, 1, 1], [1300, 0, 1], [1400, 0, 0], [1500, 2, 1], [1600, 0, 1]], rounds: [] };
    const goals = eventsOf(read({ score, kills: [] })) as GoalEvent[];

    expect(goals.map(goal => [goal.tick, goal.scorer, goal.score])).toEqual([[1000, null, [0, 1]], [1300, null, [1, 1]], [1600, null, [1, 1]]]);
    expect(eventText(goals[0], names)).toBe('Blue Bombers scored: 0–1');
  });

  it('puts a goal where the ball was brought in, two seconds before the film counts it in some matches', () => {
    const goalOf = (scored: number) => eventsOf(read({ kills: [], score: { teams: [[scored, 0, 1]], rounds: [] } }))[0] as GoalEvent;
    // Ana has the ball until 1100
    expect([1118, 1226, 1260].map(tick => [goalOf(tick).tick, goalOf(tick).scorer?.name])).toEqual([[1100, 'Ana'], [1100, 'Ana'], [1260, undefined]]);
  });

  it('tells a betrayal, and leaves out whoever is on no team', () => {
    const events = eventsOf(read({ score: { teams: [], rounds: [] }, kills: [{ tick: 700, victim: 1, killer: 0, betrayal: true }, { tick: 800, victim: 2, killer: 0 }] }));
    expect(events.map(e => eventText(e, names))).toEqual(['Ana betrayed Bo']);
    expect(eventText({ ...events[0], victim: null } as ReplayEvent, names)).toBe('Ana betrayed A player');
  });
});

describe('the previous and next event', () => {
  it('stop at the goals alone, or with them at the first death of each fight', () => {
    const events = eventsOf(read({ kills: deaths(700, 760, 870, 1200) }));
    expect(stopsOf(events, 'goals', 60).map(e => e.tick)).toEqual([1100]);
    // 760 and 870 follow within two seconds of the death before them
    expect(stopsOf(events, 'all', 60).map(e => e.tick)).toEqual([700, 1100, 1200]);
  });

  it('are gone to two seconds before they happen, never before the match', () => {
    const replay = read();
    expect(beforeEvent(replay, { tick: 1100 })).toBe(980);
    expect(beforeEvent(replay, { tick: 640 })).toBe(600);
  });

  it('go on from where it is, past the one just gone to', () => {
    const replay = read({ kills: deaths(800, 1300) });
    const stops = stopsOf(eventsOf(replay), 'all', 60);
    expect(stopFrom(replay, stops, 600, 1)?.tick).toBe(800);
    expect(stopFrom(replay, stops, 680, 1)?.tick).toBe(1100);
    expect(stopFrom(replay, stops, 1180, 1)).toBeUndefined();
    // A second after going to 1300 the one before it is meant, not the same again
    expect(stopFrom(replay, stops, 1240, -1)?.tick).toBe(1100);
    expect(stopFrom(replay, stops, 1400, -1)?.tick).toBe(1300);
    expect(stopFrom(replay, stops, 680, -1)).toBeUndefined();
  });
});

describe('the marks', () => {
  // 1200 ticks over 1200 pixels: a tick a pixel
  const marks = () => marksOf(read({ kills: [...deaths(700, 703, 704, 706, 1099), { tick: 702, victim: 0 }] }), eventsOf(read({ kills: [...deaths(700, 703, 704, 706, 1099), { tick: 702, victim: 0 }] })), 1200);

  it('put deaths of one team too close to tell apart in one, and leave the other team\'s and the goals alone', () => {
    expect(marks().map(m => [m.kind, m.team, Math.round(m.from), Math.round(m.to), m.events.length])).toEqual([
      ['death', 1, 100, 104, 3], ['death', 0, 102, 102, 1], ['death', 1, 106, 106, 1], ['death', 1, 499, 499, 1], ['goal', 0, 500, 500, 1],
    ]);
  });

  it('are none without a width or a length', () => {
    const replay = read();
    expect(marksOf(replay, eventsOf(replay), 0)).toEqual([]);
    expect(marksOf({ ...replay, end: replay.start }, eventsOf(replay), 100)).toEqual([]);
  });

  it('are found under the pointer: a goal first, then that of the pointer\'s own side', () => {
    const all = marks();
    expect(markAt(all, 499, 1)?.kind).toBe('goal');
    expect(markAt(all, 509, 1)?.kind).toBe('goal');
    expect(markAt(all, 102, 0)?.team).toBe(0);
    expect(markAt(all, 102, 1)?.team).toBe(1);
    expect(markAt(all, 98, 1)?.team).toBe(1);
    expect(markAt(all, 300, 0)).toBeNull();
  });
});
