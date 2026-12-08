import type { HaloItemDto, SpartanCatalogRegion } from '@api/models';
import { bodyPickers, coatingOptions, coreKey, coreOptions, keeping, namedOptions, pieceGroups } from './spartanOptions';

const region = (key: string, ...names: (string | null)[]): SpartanCatalogRegion =>
  ({ kind: 'REGION', key, region: 1, pieces: names.map((name, i) => ({ name, permutation: i })) });

const item = (id: number, type: string, name: string, styleId: number | null = null, hasImage = true): HaloItemDto =>
  ({ id, type, name, styleId, hasImage });

describe('spartanOptions', () => {
  it('gives the regions names a player knows, one control for both gloves and both knee pads', () => {
    const groups = pieceGroups([
      region('225833582', 'Brace'), region('-2012771059', 'Brace', 'Pad'), region('r_hand', 'Grip'), region('l_hand', 'Grip'),
      region('helmet', 'Owl', '008-001-spi-b744c059', null), region('l_shoulder_pad', 'Twin'), region('l_leg', 'Peg'), region('12345', 'Odd'),
      region('wrist_attachment', null), { ...region('kit', 'Kit'), kind: 'KIT' },
    ], {});

    expect(groups.map(g => [g.id, g.label, g.keys, g.pieces])).toEqual([
      ['helmet', 'Helmet', ['helmet'], ['Owl']],
      ['l_shoulder_pad', 'Left shoulder', ['l_shoulder_pad'], ['Twin']],
      ['gloves', 'Gloves', ['r_hand', 'l_hand'], ['Grip']],
      ['knees', 'Knee pads', ['225833582', '-2012771059'], ['Brace', 'Pad']],
      ['l_leg', 'Left leg', ['l_leg'], ['Peg']],
      ['12345', 'Other piece', ['12345'], ['Odd']],
    ]);
  });

  it('keeps a control for each side when the saved pieces differ', () => {
    const groups = pieceGroups([region('l_hand', 'Grip', 'Claw'), region('r_hand', 'Grip', 'Claw')], { l_hand: 'Grip', r_hand: 'Claw' });

    expect(groups.map(g => [g.id, g.label])).toEqual([['l_hand', 'Left glove'], ['r_hand', 'Right glove']]);
  });

  it('keeps a control for each side when only one has a saved piece', () => {
    const groups = pieceGroups([region('l_hand', 'Grip'), region('r_hand', 'Grip')], { r_hand: 'Grip' });

    expect(groups.map(g => g.id)).toEqual(['l_hand', 'r_hand']);
  });

  it('pictures a piece by Halo\'s item of its name and type', () => {
    const options = namedOptions(['Owl', 'Bare'], [item(4, 'ArmorHelmet', 'OWL'), item(5, 'ArmorGlove', 'Bare')], 'ArmorHelmet');

    expect(options).toEqual([{ value: 'Bare', name: 'Bare', image: null }, { value: 'Owl', name: 'Owl', image: '/api/spartan/items/4/image' }]);
  });

  it('offers the coatings Halo names, once each', () => {
    const options = coatingOptions(['7', '8', '9'], [
      item(1, 'ArmorCoating', 'Launch', 8), item(2, 'ArmorCoating', 'Ash', 7, false), item(3, 'ArmorCoating', 'Launch again', 8),
      item(4, 'WeaponCoating', 'Gold', 9), item(5, 'ArmorCoating', 'Not rendered', 11),
    ], 'ArmorCoating');

    expect(options).toEqual([{ value: '7', name: 'Ash', image: null }, { value: '8', name: 'Launch', image: '/api/spartan/items/1/image' }]);
  });

  it('takes a coating from the item of its id that has the picture', () => {
    const options = coatingOptions(['8'], [
      item(1, 'ArmorCoating', 'Bare', 8, false), item(2, 'ArmorCoating', 'Pictured', 8), item(3, 'ArmorCoating', 'Later', 8),
    ], 'ArmorCoating');

    expect(options).toEqual([{ value: '8', name: 'Pictured', image: '/api/spartan/items/2/image' }]);
  });

  it('keeps a saved value nothing names', () => {
    const options = [{ value: '7', name: 'Ash', image: null }];

    expect(keeping(options, '')).toBe(options);
    expect(keeping(options, '7')).toBe(options);
    expect(keeping(options, '99').map(o => o.value)).toEqual(['99', '7']);
  });

  it('offers a body control only for a part of the body with an option past the default, and none without a body', () => {
    const pickers = bodyPickers({ bodyTypes: ['Medium'], leftArm: ['None', 'Extremity', 'Full'], rightArm: ['None'], leftLeg: ['None'], rightLeg: ['None', 'Full'] });

    expect(pickers.map(p => p.id)).toEqual(['leftArm', 'rightLeg']);
    expect(pickers[0].options.map(o => o.name)).toEqual(['Prosthetic hand', 'Prosthetic arm']);
    expect(pickers[1]).toEqual(jasmine.objectContaining({ label: 'Right leg', emptyLabel: 'No prosthetic' }));
    expect(pickers[1].options).toEqual([{ value: 'Full', name: 'Prosthetic leg', image: null }]);
    expect(bodyPickers(null)).toEqual([]);
  });

  it('compares core names without case, punctuation, "MK" for "Mark" or a trailing "Core"', () => {
    expect(['Mark VII', 'MK VII', 'mk. vii core', 'Mark V [B]', 'Mark V (B) Core'].map(coreKey))
      .toEqual(['mark vii', 'mark vii', 'mark vii', 'mark v b', 'mark v b']);
  });

  it('pictures each core by Halo\'s core item of its name, leaving the others without', () => {
    const options = coreOptions(['Mark VII', 'Mark V [B]', 'Yoroi', 'Chimera'], [
      item(1, 'ArmorCore', 'MK VII'), item(2, 'ArmorCore', 'Mark V (B) Core'), item(3, 'ArmorHelmet', 'Yoroi'),
      item(4, 'ArmorCore', 'Chimera', null, false), item(5, 'ArmorCore', 'Mark VII Core'),
    ]);

    expect(options).toEqual([
      { value: 'Mark VII', name: 'Mark VII', image: '/api/spartan/items/1/image' },
      { value: 'Mark V [B]', name: 'Mark V [B]', image: '/api/spartan/items/2/image' },
      { value: 'Yoroi', name: 'Yoroi', image: null },
      { value: 'Chimera', name: 'Chimera', image: null },
    ]);
  });

  it('prefers the core item of exactly the core\'s name, and never matches a name with nothing to compare', () => {
    const options = coreOptions(['Mark VII', '???'], [
      item(1, 'ArmorCore', 'Mark VII Core'), item(2, 'ArmorCore', 'mark vii'), item(3, 'ArmorCore', '???'),
    ]);

    expect(options.map(o => o.image)).toEqual(['/api/spartan/items/2/image', null]);
    expect(coreKey('Yōroi')).toBe('yoroi');
  });
});
