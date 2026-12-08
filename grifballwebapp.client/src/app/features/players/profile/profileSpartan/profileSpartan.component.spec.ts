import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import type { HaloItemDto, SpartanCatalog, SpartanProfileDto } from '@api/models';
import { SPARTAN_SCENE, SpartanScene } from '../spartanViewer/spartanScene';
import { ProfileSpartanComponent } from './profileSpartan.component';

/** A choice with the default body (Medium, no prosthetics). */
const noBody = { bodyType: null, leftArm: null, rightArm: null, leftLeg: null, rightLeg: null };

const stateUrl = '/api/me/spartan';
const items: HaloItemDto[] = [
  { id: 1, type: 'ArmorCoating', name: 'Ashen', styleId: 3, hasImage: true },
  { id: 2, type: 'WeaponCoating', name: 'Five', styleId: 5, hasImage: false },
  { id: 3, type: 'WeaponCoating', name: 'Six', styleId: 6, hasImage: false },
  { id: 4, type: 'WeaponCoating', name: 'Eight', styleId: 8, hasImage: false },
  { id: 9, type: 'ArmorCore', name: 'MK VII', styleId: null, hasImage: true },
];
const catalog: SpartanCatalog = {
  coatings: ['3'],
  visors: ['Mirror'],
  pendingCores: [],
  poses: [],
  cores: [
    { name: 'Mark VII', regions: [
      { key: 'helmet', kind: 'REGION', region: 1, pieces: [{ name: 'Eod', permutation: 1 }, { name: null, permutation: 2 }] },
      { key: 'wheel', kind: 'OTHER', region: 2, pieces: [{ name: 'Round', permutation: 1 }] },
      { key: 'unnamed', kind: 'REGION', region: 3, pieces: [{ name: null, permutation: 1 }] },
    ], body: { bodyTypes: ['Small', 'Medium', 'Large'], leftArm: ['None', 'Extremity', 'Half', 'Full'], rightArm: ['None', 'Full'], leftLeg: ['None', 'Full'], rightLeg: ['None'] } },
    { name: 'Mark V', regions: [], body: null },
  ],
  weapons: [
    { name: 'VK78 Commando Rifle', coreType: 'WeaponCommando', tags: [-40348340], coatings: ['5', '6'] },
    { name: 'Gravity Hammer', coreType: 'WeaponGravityHammer', tags: [32486], coatings: ['7', '8'] },
    { name: 'Energy Sword', coreType: null, tags: [44604], coatings: ['9'] },
  ],
};

function profile(changes: Partial<SpartanProfileDto> = {}): SpartanProfileDto {
  return { choice: null, files: [], hasEquippedSet: true, progress: null, queuePosition: null, retryAt: null, renderError: null, renderState: null, renderedAt: null, weapon: null, ...changes };
}

describe('ProfileSpartanComponent', () => {
  let fixture: ComponentFixture<ProfileSpartanComponent>;
  let http: HttpTestingController;
  let snackBar: jasmine.SpyObj<MatSnackBar>;
  let shown: string[];

  beforeEach(() => {
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    shown = [];
    const scene: SpartanScene = { show: async url => { shown.push(url); return []; }, play: () => undefined, dispose: () => undefined };
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), { provide: MatSnackBar, useValue: snackBar }, { provide: SPARTAN_SCENE, useValue: async () => scene }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ProfileSpartanComponent);
    fixture.componentRef.setInput('userID', 21);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent!.replace(/\s+/g, ' ');
  const button = (label: string) => Array.from(el().querySelectorAll<HTMLButtonElement>('button')).find(b => b.textContent!.trim() === label);
  const trigger = (selector: string) => el().querySelector<HTMLButtonElement>(selector)!;
  /** Opens a picker, if it is not open, and gives the values it offers. */
  const offered = (selector: string) => {
    if (trigger(selector).getAttribute('aria-expanded') !== 'true')
      trigger(selector).click();
    fixture.detectChanges();
    return Array.from(el().querySelectorAll<HTMLButtonElement>(`${selector}-panel .picker-option`)).map(o => o.dataset['value']);
  };
  const pick = (selector: string, value: string) => {
    offered(selector);
    el().querySelector<HTMLButtonElement>(`${selector}-panel .picker-option[data-value="${value}"]`)!.click();
    fixture.detectChanges();
  };
  const picked = (selector: string) => trigger(selector).dataset['value'];

  async function load(p: SpartanProfileDto): Promise<void> {
    http.expectOne({ method: 'GET', url: stateUrl }).flush(p);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function openForm(p: SpartanProfileDto): Promise<void> {
    await load(p);
    button('Choose a Spartan')!.click();
    http.expectOne('/api/spartan/catalog').flush(catalog);
    http.expectOne('/api/spartan/items').flush(items);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('shows nothing of the state until it loads', () => {
    expect(el().querySelector('.spartan-actions')).toBeNull();
    http.expectOne(stateUrl);
  });

  it('says the equipped set shows when there is no choice', async () => {
    await load(profile());
    expect(text()).toContain('Showing the set you have equipped in Halo Infinite.');
    expect(button('Use my equipped set')).toBeUndefined();
  });

  it('says the chosen Spartan shows, and offers going back to the equipped set', async () => {
    await load(profile({ choice: { core: 'Mark VII', armor: null, parts: null, coating: null, visor: null, disableDamage: false, weaponCoatings: null, ...noBody } }));
    expect(text()).toContain('Showing the Spartan you chose.');
    button('Use my equipped set')!.click();
    http.expectOne({ method: 'POST', url: '/api/me/spartan/clear' }).flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
  });

  it('asks the user to choose when no equipped set is known', async () => {
    await load(profile({ hasEquippedSet: false }));
    expect(text()).toContain('No equipped set is known for your account yet');
  });

  it('shows the render state', async () => {
    await load(profile({ renderState: 'Requested' }));
    expect(text()).toContain('It is waiting to render.');
    fixture.componentInstance.render();
    http.expectOne('/api/me/spartan/render').flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile({ renderState: 'Rendering' }));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(text()).toContain('It is rendering.');
  });

  it('says the place in line, or when a render is tried again', async () => {
    await load(profile({ renderState: 'Requested', queuePosition: 3 }));
    expect(text()).toContain('Your render is number 3 in line.');
    fixture.componentInstance.render();
    http.expectOne('/api/me/spartan/render').flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile({ renderState: 'Requested', queuePosition: 1 }));
    fixture.detectChanges();
    expect(text()).toContain('Your render is next in line.');
    fixture.componentInstance.render();
    http.expectOne('/api/me/spartan/render').flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile({ renderState: 'Requested', retryAt: '2026-12-03T10:00:00Z' }));
    fixture.detectChanges();
    expect(text()).toContain('will be tried again at');
  });

  it('shows how far a running render has got', async () => {
    await load(profile({ renderState: 'Rendering', progress: { done: 2, total: 5 } }));
    expect(text()).toContain('2 of 5 pictures and models ready');
    expect(el().querySelector('progress')!.value).toBe(2);
  });

  it('puts one picked glove on both hands, and says while Halo\'s names are still being collected', async () => {
    await load(profile());
    button('Choose a Spartan')!.click();
    http.expectOne('/api/spartan/catalog').flush({ ...catalog, cores: [{ name: 'Mark VII', regions: [
      { key: 'l_hand', kind: 'REGION', region: 1, pieces: [{ name: 'Grip', permutation: 1 }] },
      { key: 'r_hand', kind: 'REGION', region: 2, pieces: [{ name: 'Grip', permutation: 1 }] },
    ], body: null }] });
    http.expectOne('/api/spartan/items').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(text()).toContain('still being collected');
    pick('#spartan-core', 'Mark VII');
    pick('#spartan-gloves', 'Grip');
    button('Save')!.click();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    expect(save.request.body.armor).toEqual({ l_hand: 'Grip', r_hand: 'Grip' });
    save.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
  });

  it('shows a failed render with its error, and a done one with its date', async () => {
    await load(profile({ renderState: 'Failed', renderError: 'Out of memory' }));
    expect(text()).toContain('The last render failed: Out of memory');
    button('Render again')!.click();
    http.expectOne('/api/me/spartan/render').flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile({ renderState: 'Done', renderedAt: '2026-11-20T10:00:00Z' }));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(text()).toContain('Rendered Nov 20, 2026');
  });

  it('shows its render in the showcase, from the user\'s own URLs', async () => {
    await load(profile({ files: ['neutral-body', 'glb'], renderedAt: '2026-11-20T10:00:00Z' }));
    expect(el().querySelector('img')).toBeNull();
    await fixture.whenStable();
    expect(shown).toEqual(['/api/users/21/spartan/glb?v=2026-11-20T10%3A00%3A00Z']);
  });

  it('opens the chooser with what is chosen now, after loading the catalog', async () => {
    await load(profile({ choice: { core: 'Mark VII', armor: { helmet: 'Eod' }, parts: null, coating: '3', visor: 'Mirror', disableDamage: true, weaponCoatings: null, ...noBody } }));
    button('Choose a Spartan')!.click();
    fixture.detectChanges();
    expect(text()).toContain('Loading what you can choose from');
    http.expectOne('/api/spartan/catalog').flush(catalog);
    http.expectOne('/api/spartan/items').flush(items);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(picked('#spartan-core')).toBe('Mark VII');
    expect(picked('#spartan-helmet')).toBe('Eod');
    expect(picked('#spartan-coating')).toBe('3');
    expect(trigger('#spartan-coating').textContent).toContain('Ashen');
    expect(picked('#spartan-visor')).toBe('Mirror');
    expect(el().querySelector<HTMLInputElement>('#spartan-disable-damage')!.checked).toBeTrue();
  });

  it('pictures the cores Halo has an item for, and the others not', async () => {
    await openForm(profile());
    expect(fixture.componentInstance.coreOptions().map(o => [o.value, o.image])).toEqual(
      [['Mark VII', '/api/spartan/items/9/image'], ...catalog.cores.slice(1).map(c => [c.name, null])]);
  });

  it('keeps Save off until a core is picked, and offers only named pieces of regions', async () => {
    await openForm(profile());
    expect(button('Save')!.disabled).toBeTrue();
    expect(el().querySelector('#spartan-helmet')).toBeNull();
    pick('#spartan-core', 'Mark VII');
    expect(button('Save')!.disabled).toBeFalse();
    expect(offered('#spartan-helmet')).toEqual(['', 'Eod']);
    expect(el().querySelector('#spartan-wheel')).toBeNull();
    expect(el().querySelector('#spartan-unnamed')).toBeNull();
  });

  it('saves the picked core, piece, coating and visor, and closes the form', async () => {
    await openForm(profile());
    pick('#spartan-core', 'Mark VII');
    pick('#spartan-helmet', 'Eod');
    pick('#spartan-coating', '3');
    pick('#spartan-visor', 'Mirror');
    const clean = el().querySelector<HTMLInputElement>('#spartan-disable-damage')!;
    clean.click();
    button('Save')!.click();
    fixture.detectChanges();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    expect(save.request.body).toEqual({ core: 'Mark VII', armor: { helmet: 'Eod' }, parts: null, coating: '3', visor: 'Mirror', disableDamage: false, weaponCoatings: null, ...noBody });
    save.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
    expect(el().querySelector('form')).toBeNull();
  });

  it('offers the body options the core has, under names a player knows, and saves the picked ones', async () => {
    await openForm(profile());
    pick('#spartan-core', 'Mark VII');
    expect(offered('#spartan-body-bodyType')).toEqual(['', 'Small', 'Large']);
    expect(offered('#spartan-body-leftArm')).toEqual(['', 'Extremity', 'Half', 'Full']);
    expect(text()).toContain('Prosthetic forearm and hand');
    expect(el().querySelector('#spartan-body-rightLeg')).toBeNull();
    pick('#spartan-body-bodyType', 'Large');
    pick('#spartan-body-leftArm', 'Half');
    pick('#spartan-body-leftLeg', 'Full');
    expect(trigger('#spartan-body-leftLeg').textContent).toContain('Prosthetic leg');
    button('Save')!.click();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    expect(save.request.body).toEqual(jasmine.objectContaining({ bodyType: 'Large', leftArm: 'Half', rightArm: null, leftLeg: 'Full', rightLeg: null }));
    save.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
  });

  it('opens with the saved body, and leaves it out for a core that cannot show it', async () => {
    await openForm(profile({ choice: { core: 'Mark VII', armor: null, parts: null, coating: null, visor: null, disableDamage: true, weaponCoatings: null, ...noBody, bodyType: 'Small', rightArm: 'Full' } }));
    expect(picked('#spartan-body-bodyType')).toBe('Small');
    expect(picked('#spartan-body-rightArm')).toBe('Full');
    expect(picked('#spartan-body-leftArm')).toBe('');
    pick('#spartan-core', 'Mark V');
    expect(el().querySelector('#spartan-body-bodyType')).toBeNull();
    button('Save')!.click();
    expect(http.expectOne({ method: 'POST', url: stateUrl }).request.body).toEqual(jasmine.objectContaining(noBody));
  });

  it('offers a coating for the weapon its stance holds and for the hammer and sword, and keeps those chosen for other weapons', async () => {
    await openForm(profile({ weapon: 'VK78 Commando Rifle', choice: { core: 'Mark VII', armor: null, parts: null, coating: null, visor: null, disableDamage: true, weaponCoatings: { 'Other Gun': '3' }, ...noBody } }));
    expect(offered('#spartan-coating-VK78-Commando-Rifle')).toEqual(['', '5', '6']);
    expect(text()).toContain('VK78 Commando Rifle coating');
    expect(text()).toContain('Gravity Hammer coating');
    expect(text()).toContain('Energy Sword coating');
    pick('#spartan-coating-VK78-Commando-Rifle', '6');
    pick('#spartan-coating-Gravity-Hammer', '8');
    button('Save')!.click();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    expect(save.request.body.weaponCoatings).toEqual({ 'Other Gun': '3', 'VK78 Commando Rifle': '6', 'Gravity Hammer': '8' });
    save.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
  });

  it('drops a weapon coating when Equipped in Halo is picked', async () => {
    await openForm(profile({ weapon: 'VK78 Commando Rifle', choice: { core: 'Mark VII', armor: null, parts: null, coating: null, visor: null, disableDamage: true, weaponCoatings: { 'VK78 Commando Rifle': '5' }, ...noBody } }));
    expect(picked('#spartan-coating-VK78-Commando-Rifle')).toBe('5');
    pick('#spartan-coating-VK78-Commando-Rifle', '');
    fixture.componentInstance.save();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    expect(save.request.body.weaponCoatings).toBeNull();
    save.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
  });

  it('offers the hammer and sword coatings alone when the stance holds no weapon', async () => {
    await openForm(profile());
    expect(el().querySelector('#spartan-coating-VK78-Commando-Rifle')).toBeNull();
    expect(el().querySelector('#spartan-coating-Gravity-Hammer')).not.toBeNull();
    expect(el().querySelector('#spartan-coating-Energy-Sword')).not.toBeNull();
  });

  it('drops the picked pieces when the core changes, and an unpicked piece is left out', async () => {
    await openForm(profile());
    pick('#spartan-core', 'Mark VII');
    pick('#spartan-helmet', 'Eod');
    pick('#spartan-helmet', '');
    expect(Object.values(fixture.componentInstance.form.getRawValue().armor).filter(Boolean)).toEqual([]);
    pick('#spartan-helmet', 'Eod');
    pick('#spartan-core', 'Mark V');
    expect(Object.values(fixture.componentInstance.form.getRawValue().armor).filter(Boolean)).toEqual([]);
  });

  it('keeps the saved parts only while the core is the same', async () => {
    const parts = [{ region: 'helmet', permutation: 3 }] as never;
    await openForm(profile({ choice: { core: 'Mark VII', armor: null, parts, coating: null, visor: null, disableDamage: false, weaponCoatings: null, ...noBody } }));
    button('Save')!.click();
    const same = http.expectOne({ method: 'POST', url: stateUrl });
    expect(same.request.body.parts).toEqual(parts);
    same.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());

    fixture.componentInstance.edit();
    fixture.componentInstance.form.controls.core.setValue('Mark V');
    fixture.componentInstance.save();
    expect(http.expectOne({ method: 'POST', url: stateUrl }).request.body.parts).toBeNull();
  });

  const twoHelmetCores: SpartanCatalog = { ...catalog, cores: ['Mark VII', 'Chimera'].map(name => ({ name, regions: [
    { key: 'helmet', kind: 'REGION', region: 1, pieces: [{ name: 'Eod', permutation: 1 }, { name: 'Owl', permutation: 2 }] },
  ], body: null })) };

  async function openWith(p: SpartanProfileDto, offeredCatalog: SpartanCatalog): Promise<void> {
    await load(p);
    button('Choose a Spartan')!.click();
    http.expectOne('/api/spartan/catalog').flush(offeredCatalog);
    http.expectOne('/api/spartan/items').flush(items);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const savedArmor = () => {
    button('Save')!.click();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    const armor = save.request.body.armor;
    save.flush('', { status: 200, statusText: 'OK' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
    return armor;
  };

  it('keeps a piece picked after the core was changed', async () => {
    await openWith(profile(), twoHelmetCores);
    pick('#spartan-core', 'Mark VII');
    pick('#spartan-helmet', 'Eod');
    pick('#spartan-core', 'Chimera');
    expect(picked('#spartan-helmet')).toBe('');
    pick('#spartan-helmet', 'Owl');
    expect(savedArmor()).toEqual({ helmet: 'Owl' });
  });

  it('keeps a piece picked after the editor was opened again', async () => {
    await openWith(profile({ choice: { core: 'Mark VII', armor: { helmet: 'Eod' }, parts: null, coating: null, visor: null, disableDamage: true, weaponCoatings: null, ...noBody } }), twoHelmetCores);
    button('Choose a Spartan')!.click();
    fixture.detectChanges();
    pick('#spartan-helmet', 'Owl');
    expect(savedArmor()).toEqual({ helmet: 'Owl' });
  });

  it('keeps a saved piece that has only an item id for a name', async () => {
    const hidden = '008-001-spi-b744c059';
    const regions = [
      { key: 'l_shoulder_pad', kind: 'REGION', region: 1, pieces: [{ name: hidden, permutation: 1 }] },
      { key: 'helmet', kind: 'REGION', region: 2, pieces: [{ name: 'Eod', permutation: 1 }, { name: hidden, permutation: 2 }] },
    ];
    const armor = { helmet: hidden, l_shoulder_pad: hidden };
    await openWith(profile({ choice: { core: 'Mark VII', armor, parts: null, coating: null, visor: null, disableDamage: true, weaponCoatings: null, ...noBody } }),
      { ...catalog, cores: [{ name: 'Mark VII', regions, body: null }] });
    expect(trigger('#spartan-helmet').textContent).toContain('Your current pick');
    expect(savedArmor()).toEqual(armor);
  });

  it('has nothing to offer or save before anything has loaded', () => {
    const component = fixture.componentInstance;
    expect(component.armorCoatings()).toEqual([]);
    expect(component.visorOptions()).toEqual([]);
    expect(component.pieceOptions().size).toBe(0);
    component.save();
    const save = http.expectOne({ method: 'POST', url: stateUrl });
    expect(save.request.body.armor).toEqual({});
    http.expectOne(stateUrl);
    save.flush('', { status: 500, statusText: 'down' });
  });

  it('offers pieces and weapon coatings while Halo\'s names are still on their way', async () => {
    await load(profile());
    button('Choose a Spartan')!.click();
    http.expectOne('/api/spartan/catalog').flush(catalog);
    const names = http.expectOne('/api/spartan/items');
    // Not whenStable: the app is not stable while that request is out
    fixture.detectChanges();
    pick('#spartan-core', 'Mark VII');
    expect(offered('#spartan-helmet')).toEqual(['', 'Eod']);
    expect(offered('#spartan-coating-Gravity-Hammer')).toEqual(['']);
    names.flush(items);
  });

  it('closes the form on Cancel without saving', async () => {
    await openForm(profile());
    button('Cancel')!.click();
    fixture.detectChanges();
    expect(el().querySelector('form')).toBeNull();
  });

  it('clears the choice from the component and closes the form', async () => {
    await openForm(profile({ choice: { core: 'Mark VII', armor: null, parts: null, coating: null, visor: null, disableDamage: false, weaponCoatings: null, ...noBody } }));
    fixture.componentInstance.reset();
    fixture.detectChanges();
    expect(el().querySelector('form')).toBeNull();
    http.expectOne({ method: 'POST', url: '/api/me/spartan/clear' }).flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne({ method: 'GET', url: stateUrl }).flush(profile());
  });

  it('disables the buttons while a request is running', async () => {
    await load(profile());
    fixture.componentInstance.render();
    fixture.detectChanges();
    expect(button('Choose a Spartan')!.disabled).toBeTrue();
    expect(button('Render again')!.disabled).toBeTrue();
    http.expectOne('/api/me/spartan/render').flush('', { status: 500, statusText: 'down' });
    fixture.detectChanges();
    expect(button('Render again')!.disabled).toBeFalse();
  });
});
