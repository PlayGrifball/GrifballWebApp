import * as THREE from 'three';
import { DEFAULT_HUD_COLORS } from '@shared/charts/hudColors';
import { gameScoreboard, litSegments, placeOf, readGameScoreboard } from './gameScoreboard';
import { teamColor } from './replayCourt';
import { boardScoreAt, readReplay } from './replayFile';
import { sampleReplayFile } from './replayFile.testing';

describe('gameScoreboard', () => {
  // The digits of the map the board was read from: each team's seven segments, and the ones lit for 0, 1 and 3
  const environment = () => ({
    scoreboard: {
      teams: [
        { team: 0, segments: [2011, 2017, 2018, 2019, 2020, 2021, 2022], scores: { '0': [2011, 2017, 2019, 2020, 2021, 2022], '1': [2019, 2022], '3': [2017, 2018, 2019, 2021, 2022] } },
        { team: 1, segments: [2009, 2010, 2012, 2013, 2014, 2015, 2023], scores: { '0': [2009, 2010, 2012, 2014, 2015, 2023], '2': [2012, 2013, 2014, 2015, 2023] } },
      ],
    },
  });
  const named = (name: string, kept?: string) => {
    const node = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial({ emissive: 0xffffff, emissiveIntensity: 13 }));
    node.name = name;
    if (kept) node.userData['name'] = kept;
    return node;
  };
  const court = () => {
    const root = new THREE.Group();
    const wall = named('Angled_Wall_Standard_B');
    const banner = named('Team_Banner_@2006', 'Team Banner @2006');
    const segments = [2009, 2010, 2011, 2012, 2013, 2014, 2015, 2017, 2018, 2019, 2020, 2021, 2022, 2023].flatMap(place => [
      named(`Fluorescent_Exposed_Small_wo_Light_@${place}`, `Fluorescent Exposed Small w/o Light @${place}`),
      named(`Fluorescent_Exposed_Small_wo_Light_@${place}001`, `Fluorescent Exposed Small w/o Light @${place}.001`),
    ]);
    root.add(wall, banner, ...segments);
    return { root, wall, banner, segments };
  };
  const inOrder = (places: Iterable<number>) => [...places].sort((a, b) => a - b);
  const shown = (segments: THREE.Object3D[]) => inOrder(new Set(segments.filter(node => node.visible).map(node => placeOf(node) ?? -1)));

  it('reads the board of a court\'s file, and none from a file without one or with one that is not a board', () => {
    expect(readGameScoreboard(environment())?.teams.map(team => team.team)).toEqual([0, 1]);
    expect(readGameScoreboard(environment())?.teams[1].scores[2]).toEqual([2012, 2013, 2014, 2015, 2023]);
    for (const none of [undefined, null, {}, { scoreboard: null }, { scoreboard: { teams: [] } }, { scoreboard: { teams: 'x' } },
      { scoreboard: { teams: [{ team: 0, segments: [1], scores: { one: [1] } }] } }, { scoreboard: { teams: [{ team: 0, segments: [1.5], scores: {} }] } },
      { scoreboard: { teams: [{ team: -1, segments: [1], scores: {} }] } }, { scoreboard: { teams: [{ team: 0, segments: [1], scores: { '0': 'x' } }] } },
      { scoreboard: { teams: [{ team: 0, segments: [1] }] } }, { scoreboard: { teams: [7] } }])
      expect(readGameScoreboard(none)).withContext(JSON.stringify(none)).toBeNull();
  });

  it('lights each team\'s segments for its own score, and none for a score the map\'s script shows nothing for', () => {
    const board = readGameScoreboard(environment())!;

    expect(inOrder(litSegments(board, [3, 2]))).toEqual([2012, 2013, 2014, 2015, 2017, 2018, 2019, 2021, 2022, 2023]);
    expect(inOrder(litSegments(board, [1, 0]))).toEqual([2009, 2010, 2012, 2014, 2015, 2019, 2022, 2023]);
    expect([...litSegments(board, [6, 1])]).withContext('a score above the board\'s last, and one it skips').toEqual([]);
    expect([...litSegments(board, [])]).withContext('no score yet is 0').toHaveSize(12);
  });

  it('has beside each color the score of the team the replay draws in that color, all through a real match', () => {
    // As the map's file has them: how far along the wall each team's banner hangs and its color, and each digit's segments
    const banners = [{ team: 0, along: -0.91, color: [0.067, 0.479, 0.991] }, { team: 1, along: 0.91, color: [0.991, 0.15, 0.15] }];
    const along = new Map([
      [2009, 1.84], [2010, 2.65], [2012, 2.65], [2013, 2.25], [2014, 2.25], [2015, 2.24], [2023, 1.84],
      [2011, -1.84], [2017, -2.26], [2018, -2.25], [2019, -2.65], [2020, -1.84], [2021, -2.25], [2022, -2.65],
    ]);
    const digits: Record<number, Record<string, number[]>> = {
      0: { 0: [2011, 2017, 2019, 2020, 2021, 2022], 1: [2019, 2022], 2: [2017, 2018, 2019, 2020, 2021], 3: [2017, 2018, 2019, 2021, 2022], 4: [2011, 2018, 2019, 2022] },
      1: { 0: [2009, 2010, 2012, 2014, 2015, 2023], 1: [2009, 2023], 2: [2012, 2013, 2014, 2015, 2023], 3: [2009, 2013, 2014, 2015, 2023], 4: [2009, 2010, 2013, 2023], 5: [2009, 2010, 2013, 2014, 2015] },
    };
    const board = readGameScoreboard({ scoreboard: { teams: [0, 1].map(team => ({ team, segments: [...new Set(Object.values(digits[team]).flat())], scores: digits[team] })) } })!;
    // The goals of a real match, 4 to 5: the second team scores first
    const replay = readReplay(sampleReplayFile({
      film: { tick_rate: 60, end: 75810, match_start: 1941 },
      score: { teams: [[6478, 1, 1], [14720, 1, 2], [28000, 0, 1], [31769, 0, 2], [35280, 0, 3], [40177, 1, 3], [58711, 0, 4], [69910, 1, 4], [74995, 1, 5]], rounds: [6959, 15201, 28482, 32251, 35761, 40659, 59191, 70390] },
    }));

    for (const [tick, blue, red] of [[2000, 0, 0], [7000, 0, 1], [16000, 0, 2], [28500, 1, 2], [41000, 3, 3], [75810, 4, 5]]) {
      const lit = [...litSegments(board, [0, 1].map(team => boardScoreAt(replay, team, tick)))];
      for (const banner of banners) {
        const drawn = teamColor(DEFAULT_HUD_COLORS, banner.team);
        const score = banner.color[2] > banner.color[0] ? blue : red;
        expect(drawn).withContext('the replay\'s color is the banner\'s').toBe(banner.color[2] > banner.color[0] ? DEFAULT_HUD_COLORS.blue : DEFAULT_HUD_COLORS.red);
        const beside = lit.filter(place => Math.sign(along.get(place)!) === Math.sign(banner.along));
        expect(inOrder(beside)).withContext(`${score} beside team ${banner.team} at ${tick}`).toEqual(inOrder(digits[banner.team][score]));
      }
    }
  });

  it('finds the place in the map a node is named after, by the name the file has', () => {
    expect(placeOf(named('Fluorescent_@2009001', 'Fluorescent @2009.001'))).toBe(2009);
    expect(placeOf(named('Fluorescent @2010'))).toBe(2010);
    expect(placeOf(named('Wall'))).toBeNull();
    expect(placeOf(named('Wall@7'))).toBeNull();
  });

  it('shows the segments of the scores and hides the others, whatever was shown before', () => {
    const { root, wall, banner, segments } = court();
    const board = gameScoreboard(root, environment())!;

    board.show([3, 2]);
    expect(shown(segments)).toEqual([2012, 2013, 2014, 2015, 2017, 2018, 2019, 2021, 2022, 2023]);
    board.show([0, 0]);
    expect(shown(segments)).toHaveSize(12);
    board.show([3, 2]);
    expect(shown(segments)).withContext('back at a later moment: the same picture').toEqual([2012, 2013, 2014, 2015, 2017, 2018, 2019, 2021, 2022, 2023]);
    board.show([9, 9]);
    expect(shown(segments)).toEqual([]);
    expect(wall.visible && banner.visible).withContext('nothing but the segments is touched').toBeTrue();
    expect((segments[0].material as THREE.MeshStandardMaterial).emissiveIntensity).withContext('a segment keeps its glow').toBe(13);
  });

  it('knows a segment\'s parts, its pieces too, from the rest of the court', () => {
    const { root, wall, segments } = court();
    const piece = named('piece');
    segments[0].add(piece);
    const board = gameScoreboard(root, environment())!;

    expect(board.has(segments[0]) && board.has(piece)).toBeTrue();
    expect(board.has(wall)).toBeFalse();
    expect(board.segmentOf(piece)).toBe(segments[0]);
    expect(board.segmentOf(wall)).toBeUndefined();
  });

  it('leaves a court alone whose file has no board, or none of whose nodes is a segment', () => {
    const { root, segments } = court();

    expect(gameScoreboard(root, {})).toBeNull();
    const plain = new THREE.Group();
    plain.add(named('Fluorescent_Exposed_Small_wo_Light'));
    expect(gameScoreboard(plain, environment())).toBeNull();
    expect(segments.every(node => node.visible)).toBeTrue();
  });
});
