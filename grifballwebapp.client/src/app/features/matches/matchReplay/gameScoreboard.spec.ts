import * as THREE from 'three';
import { gameScoreboard, litSegments, placeOf, readGameScoreboard, SEGMENTS_SEEN } from './gameScoreboard';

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

  it('draws the segments only near enough to the eye, whichever score is shown meanwhile', () => {
    const { root, wall, segments } = court();
    // Two meters apart along the board, its middle at the root's own place
    segments.forEach((node, index) => node.position.set(index / 14 - 1, 0, 0));
    root.position.set(0, 5, 0);
    root.updateMatrixWorld(true);
    const board = gameScoreboard(root, environment())!;
    board.show([1, 2]);
    const near = shown(segments);

    board.seenFrom({ x: 0, y: 5, z: SEGMENTS_SEEN + 1 });
    expect(shown(segments)).toEqual([]);
    board.show([0, 0]);
    expect(shown(segments)).withContext('a new score from far off').toEqual([]);
    expect(wall.visible).withContext('the board stays').toBeTrue();
    board.show([1, 2]);
    board.seenFrom({ x: 0, y: 5, z: 1 - SEGMENTS_SEEN });
    expect(shown(segments)).toEqual(near);
    board.seenFrom({ x: SEGMENTS_SEEN, y: 5, z: 0 });
    expect(shown(segments).length).withContext('the far half of it alone gone').toBeLessThan(near.length);
    expect(shown(segments)).not.toEqual([]);
  });

  it('knows a segment\'s parts, its pieces too, from the rest of the court', () => {
    const { root, wall, segments } = court();
    const piece = named('piece');
    segments[0].add(piece);
    const board = gameScoreboard(root, environment())!;

    expect(board.has(segments[0]) && board.has(piece)).toBeTrue();
    expect(board.has(wall)).toBeFalse();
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
