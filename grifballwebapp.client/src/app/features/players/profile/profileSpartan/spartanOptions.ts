import type { HaloItemDto, SpartanCatalogBody, SpartanCatalogRegion } from '@api/models';

/** One thing the editor offers: what the choice stores, what it is called, and its picture when Halo gave one. */
export interface PickerOption {
  value: string;
  name: string;
  image: string | null;
}

/** One control of the editor: the render service's regions it fills, under a name a player knows. */
export interface PieceGroup {
  id: string;
  label: string;
  keys: string[];
  /** The Halo item type its pieces are, for their pictures. */
  type: string | null;
  pieces: string[];
}

interface Slot {
  id: string;
  label: string;
  /** For the slot's regions chosen apart (a saved choice with a different piece on each). */
  parts?: string[];
  type: string;
  keys: string[];
}

// Halo equips gloves and knee pads as one item for both sides; the knee pads' regions have only model region ids for keys
const slots: Slot[] = [
  { id: 'helmet', label: 'Helmet', type: 'ArmorHelmet', keys: ['helmet'] },
  { id: 'helmet_attachment', label: 'Helmet attachment', type: 'ArmorHelmetAttachment', keys: ['helmet_attachment'] },
  { id: 'l_shoulder_pad', label: 'Left shoulder', type: 'ArmorLeftShoulderPad', keys: ['l_shoulder_pad'] },
  { id: 'r_shoulder_pad', label: 'Right shoulder', type: 'ArmorRightShoulderPad', keys: ['r_shoulder_pad'] },
  { id: 'chest_attachment', label: 'Chest attachment', type: 'ArmorChestAttachment', keys: ['chest_attachment'] },
  { id: 'gloves', label: 'Gloves', parts: ['Left glove', 'Right glove'], type: 'ArmorGlove', keys: ['l_hand', 'r_hand'] },
  { id: 'wrist_attachment', label: 'Wrist', type: 'ArmorWristAttachment', keys: ['wrist_attachment'] },
  { id: 'hip_attachment', label: 'Hip', type: 'ArmorHipAttachment', keys: ['hip_attachment'] },
  { id: 'knees', label: 'Knee pads', parts: ['First knee pad', 'Second knee pad'], type: 'ArmorKneePad', keys: ['-2012771059', '225833582', 'l_knee', 'r_knee'] },
];

/** Pieces the render service names only by a Halo item id: nothing a player can tell apart. */
const itemId = /^\d{3}-\d{3}-[a-z]+-[0-9a-f]{8}$/;

/** A region's pieces a player can pick: those with a real name, and the saved one whatever it is called, so saving keeps it. */
const named = (region: SpartanCatalogRegion, saved?: string): string[] =>
  region.pieces.map(p => p.name).filter((n): n is string => !!n && (!itemId.test(n) || n === saved));

const unique = (names: string[]) => [...new Set(names)];

/** What a saved pick is called when nothing names it. */
const currentPick = 'Your current pick';

/** What a region with no slot of its own is called: its key in words, or "Other piece" for a bare id. */
function wordsFor(key: string): string {
  if (/^-?\d+$/.test(key)) return 'Other piece';
  const words = key.replace(/^l_/, 'left ').replace(/^r_/, 'right ').replaceAll('_', ' ');
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/** The controls for a core's regions that have pieces to offer, in the order a Spartan is dressed. `chosen` is the saved pieces by region key. */
export function pieceGroups(regions: SpartanCatalogRegion[], chosen: Record<string, string>): PieceGroup[] {
  const names = (r: SpartanCatalogRegion) => named(r, chosen[r.key]);
  const offered = regions.filter(r => r.kind === 'REGION' && names(r).length > 0);
  const groups = slots.flatMap(slot => {
    const own = offered.filter(r => slot.keys.includes(r.key));
    if (own.length === 0) return [];
    // A saved choice with a different piece on each side keeps a control for each
    if (own.length > 1 && new Set(own.map(r => chosen[r.key] ?? '')).size > 1)
      return own.map((r, i) => ({ id: r.key, label: slot.parts?.[i] ?? slot.label, keys: [r.key], type: slot.type, pieces: names(r) }));
    return [{ id: slot.id, label: slot.label, keys: own.map(r => r.key), type: slot.type, pieces: unique(own.flatMap(names)) }];
  });
  const others = offered.filter(r => !slots.some(s => s.keys.includes(r.key)))
    .map(r => ({ id: r.key, label: wordsFor(r.key), keys: [r.key], type: null, pieces: names(r) }));
  return [...groups, ...others];
}

export const itemImage = (item: HaloItemDto): string | null => item.hasImage ? `/api/spartan/items/${item.id}/image` : null;

/** Pieces or visors by name, each with the picture of Halo's item of that name and type. */
export function namedOptions(names: string[], items: HaloItemDto[], type: string | null): PickerOption[] {
  const pictures = new Map(items.filter(i => i.type === type && i.hasImage).map(i => [i.name.toLowerCase(), itemImage(i)]));
  return names.map(name => ({ value: name, name: itemId.test(name) ? currentPick : name, image: pictures.get(name.toLowerCase()) ?? null }))
    .sort((a, b) => a.name.localeCompare(b.name));
}

/**
 * A core's name as compared with Halo's: the render service says "Mark VII" and "Mark V [B]", Halo's items may say "MK VII"
 * or "Mark V (B) Core". Case, punctuation, a trailing "core" and "MK" for "Mark" do not tell cores apart.
 */
export const coreKey = (name: string): string =>
  name.normalize('NFKD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim().replace(/^mk\b/, 'mark').replace(/ core$/, '');

/** The cores the render service has, each with the picture of Halo's core item of its name (an item named exactly so before a looser match). */
export function coreOptions(names: string[], items: HaloItemDto[]): PickerOption[] {
  const withPicture = items.filter(i => i.type === 'ArmorCore' && i.hasImage);
  return names.map(name => {
    const key = coreKey(name);
    const found = key ? withPicture.find(i => i.name.toLowerCase() === name.toLowerCase()) ?? withPicture.find(i => coreKey(i.name) === key) : undefined;
    return { value: name, name, image: found ? itemImage(found) : null };
  });
}

/** The coatings the render service has that Halo names: the service knows them only by their style ids. */
export function coatingOptions(styles: string[], items: HaloItemDto[], type: string): PickerOption[] {
  const known = new Set(styles);
  const options = new Map<string, PickerOption>();
  for (const item of items) {
    const value = String(item.styleId);
    // Several items share a coating id, and only one of them has the picture kept
    if (item.type === type && known.has(value) && !options.get(value)?.image)
      options.set(value, { value, name: item.name, image: itemImage(item) });
  }
  return [...options.values()].sort((a, b) => a.name.localeCompare(b.name));
}

/** The options, with the saved value among them even when nothing names it (yet), so saving keeps it. */
export function keeping(options: PickerOption[], value: string): PickerOption[] {
  return value && !options.some(o => o.value === value) ? [{ value, name: currentPick, image: null }, ...options] : options;
}

/** One of the body's controls: which choice field it fills, its label, and its options past the default (the empty value). */
export interface BodyPicker {
  id: BodyField;
  label: string;
  emptyLabel: string;
  options: PickerOption[];
}

export type BodyField = 'bodyType' | 'leftArm' | 'rightArm' | 'leftLeg' | 'rightLeg';

export const bodyFields: BodyField[] = ['bodyType', 'leftArm', 'rightArm', 'leftLeg', 'rightLeg'];

/** Each body control's label, what its default (Medium, None: the empty value) is called, and what Halo's other options are called. */
const bodyControls: Record<BodyField, { label: string; emptyLabel: string; names: Record<string, string> }> = {
  bodyType: { label: 'Body type', emptyLabel: 'Medium', names: { Small: 'Small', Large: 'Large' } },
  leftArm: { label: 'Left arm', emptyLabel: 'No prosthetic', names: arm() },
  rightArm: { label: 'Right arm', emptyLabel: 'No prosthetic', names: arm() },
  leftLeg: { label: 'Left leg', emptyLabel: 'No prosthetic', names: { Full: 'Prosthetic leg' } },
  rightLeg: { label: 'Right leg', emptyLabel: 'No prosthetic', names: { Full: 'Prosthetic leg' } },
};

function arm(): Record<string, string> {
  return { Extremity: 'Prosthetic hand', Half: 'Prosthetic forearm and hand', Full: 'Prosthetic arm' };
}

/** The body controls a core offers: one for each part of its body with an option past the default, in the render service's order. */
export function bodyPickers(body: SpartanCatalogBody | null | undefined): BodyPicker[] {
  if (!body) return [];
  return bodyFields.flatMap(id => {
    const { label, emptyLabel, names } = bodyControls[id];
    const options = body[id === 'bodyType' ? 'bodyTypes' : id].filter(o => o !== 'Medium' && o !== 'None')
      .map(value => ({ value, name: names[value] ?? value, image: null }));
    return options.length ? [{ id, label, emptyLabel, options }] : [];
  });
}
