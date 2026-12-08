import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, OnInit, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, FormRecord, ReactiveFormsModule } from '@angular/forms';
import type { SpartanCatalogCore, SpartanCatalogWeapon, SpartanChoice } from '@api/models';
import { SpartanPickerComponent } from '../spartanPicker/spartanPicker.component';
import { SpartanShowcaseComponent } from '../spartanShowcase/spartanShowcase.component';
import { ProfileSpartanStore } from './profileSpartan.store';
import { BodyField, bodyFields, bodyPickers, coatingOptions, coreOptions, keeping, namedOptions, pieceGroups, PickerOption } from './spartanOptions';

/** Grifball's own weapons: every rendered model also holds them, in the poses that carry them. */
const GRIFBALL_WEAPONS = ['Gravity Hammer', 'Energy Sword'];

/** The signed-in user's Spartan on their profile: the files rendered for them, and a choice of core, pieces, coating, visor, body and weapon coatings that replaces their equipped set. */
@Component({
  selector: 'app-profile-spartan',
  imports: [DatePipe, ReactiveFormsModule, SpartanPickerComponent, SpartanShowcaseComponent],
  templateUrl: './profileSpartan.component.html',
  styleUrl: './profileSpartan.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ProfileSpartanStore],
})
export class ProfileSpartanComponent implements OnInit {
  private readonly store = inject(ProfileSpartanStore);

  readonly userID = input.required<number>();

  readonly profile = this.store.profile;
  readonly catalog = this.store.catalog;
  readonly busy = this.store.busy;
  readonly items = this.store.items;

  readonly editing = signal(false);
  readonly form = new FormGroup({
    core: new FormControl('', { nonNullable: true }),
    armor: new FormRecord<FormControl<string>>({}),
    coating: new FormControl('', { nonNullable: true }),
    visor: new FormControl('', { nonNullable: true }),
    disableDamage: new FormControl(true, { nonNullable: true }),
    weaponCoatings: new FormRecord<FormControl<string>>({}),
    /** The body: Halo's body type and each limb's prosthetic, empty for the default (Medium, None). */
    body: new FormGroup({
      bodyType: new FormControl('', { nonNullable: true }),
      leftArm: new FormControl('', { nonNullable: true }),
      rightArm: new FormControl('', { nonNullable: true }),
      leftLeg: new FormControl('', { nonNullable: true }),
      rightLeg: new FormControl('', { nonNullable: true }),
    }),
  });
  /** The pieces the open form starts from, by region key, for the controls a region's arrival creates. */
  private readonly seed = signal<Record<string, string>>({});
  /** Grows whenever the pickers' controls are replaced: a picker is bound to the control it was made with, so it is made again. */
  readonly generation = signal(0);

  readonly core = toSignal(this.form.controls.core.valueChanges, { initialValue: '' });
  readonly cores = computed(() => this.catalog()?.cores ?? []);
  readonly selectedCore = computed<SpartanCatalogCore | undefined>(() => this.cores().find(c => c.name === this.core()));
  /** The weapons whose coating the choice can pick: the one the rendered stance holds, then the Grifball weapons. */
  readonly coatableWeapons = computed(() => {
    const weapons = this.catalog()?.weapons ?? [];
    const names = [...new Set([this.profile()?.weapon, ...GRIFBALL_WEAPONS].filter((n): n is string => !!n))];
    return names.map(n => weapons.find(w => w.name === n)).filter((w): w is SpartanCatalogWeapon => !!w);
  });
  /** The body controls the core offers: a core without (say) body types shows no body type control. */
  readonly bodyPickers = computed(() => bodyPickers(this.selectedCore()?.body));
  /** The controls for the core's pieces, which the choice can pick by name. */
  readonly groups = computed(() => pieceGroups(this.selectedCore()?.regions ?? [], this.seed()));

  // The generation is in each item's key, not in the template's track expression: @for works old keys out again with
  // the current state, so a changing expression would match every old picker to its new item and keep it
  readonly armorPickers = computed(() => this.groups().map(g => ({ ...g, key: `${this.generation()}:${g.id}` })));
  readonly weaponPickers = computed(() => this.coatableWeapons().map(w => ({ ...w, key: `${this.generation()}:${w.name}` })));

  readonly coreOptions = computed<PickerOption[]>(() => coreOptions(this.cores().map(c => c.name), this.items() ?? []));
  readonly pieceOptions = computed(() => new Map(this.groups().map(g => [g.id, namedOptions(g.pieces, this.items() ?? [], g.type)])));
  readonly armorCoatings = computed(() =>
    keeping(coatingOptions(this.catalog()?.coatings ?? [], this.items() ?? [], 'ArmorCoating'), this.profile()?.choice?.coating ?? ''));
  readonly visorOptions = computed(() => namedOptions(this.catalog()?.visors ?? [], this.items() ?? [], 'ArmorVisor'));
  readonly weaponOptions = computed(() => new Map(this.coatableWeapons().map(w => [w.name,
    keeping(coatingOptions(w.coatings, this.items() ?? [], 'WeaponCoating'), this.profile()?.choice?.weaponCoatings?.[w.name] ?? '')])));
  /** Halo's names and pictures are fetched a few at a time: until some are in, coatings cannot be told apart. */
  readonly namesMissing = computed(() => this.items()?.length === 0);

  constructor() {
    this.form.controls.core.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      this.seed.set({});
      this.generation.update(g => g + 1);
      for (const key of Object.keys(this.form.controls.armor.controls))
        this.form.controls.armor.removeControl(key);
    });
    effect(() => {
      this.groups();
      untracked(() => this.syncPieces());
    });
    effect(() => {
      this.coatableWeapons();
      untracked(() => this.syncWeaponCoatings());
    });
  }

  ngOnInit(): void {
    this.store.load();
  }

  edit(): void {
    const choice = this.profile()?.choice;
    this.form.controls.core.setValue(choice?.core ?? '');
    this.form.controls.coating.setValue(choice?.coating ?? '');
    this.form.controls.visor.setValue(choice?.visor ?? '');
    this.form.controls.disableDamage.setValue(choice?.disableDamage ?? true);
    for (const field of bodyFields)
      this.form.controls.body.controls[field].setValue(choice?.[field] ?? '');
    for (const name of Object.keys(this.form.controls.weaponCoatings.controls))
      this.form.controls.weaponCoatings.removeControl(name);
    this.syncWeaponCoatings();
    this.seed.set({ ...(choice?.armor ?? {}) });
    this.syncPieces();
    this.store.loadCatalog();
    this.store.loadItems();
    this.editing.set(true);
  }

  cancel(): void {
    this.editing.set(false);
  }

  save(): void {
    const { core, coating, visor, disableDamage, armor, weaponCoatings, body } = this.form.getRawValue();
    const choice: SpartanChoice = {
      core,
      armor: this.armorOf(armor),
      parts: this.profile()?.choice?.core === core ? this.profile()?.choice?.parts ?? null : null,
      coating: coating || null,
      visor: visor || null,
      disableDamage,
      weaponCoatings: this.weaponCoatings(weaponCoatings),
      ...this.bodyOf(body),
    };
    this.store.save(choice);
    this.editing.set(false);
  }

  reset(): void {
    this.store.reset();
    this.editing.set(false);
  }

  render(): void {
    this.store.render();
  }

  /** The coatings chosen per weapon: each offered weapon gets the picked one (or none for Equipped in Halo), the others keep theirs. */
  private weaponCoatings(picked: Record<string, string>): Record<string, string> | null {
    const coatings: Record<string, string> = { ...(this.profile()?.choice?.weaponCoatings ?? {}) };
    for (const [weapon, coating] of Object.entries(picked)) {
      if (coating)
        coatings[weapon] = coating;
      else
        delete coatings[weapon];
    }
    return Object.keys(coatings).length ? coatings : null;
  }

  /** The body picked, as far as the chosen core offers it: a pick a core switched from offered is left out (its default). */
  private bodyOf(picked: Record<BodyField, string>): Record<BodyField, string | null> {
    const offered = this.bodyPickers();
    return Object.fromEntries(bodyFields.map(field => {
      const value = picked[field];
      return [field, offered.some(p => p.id === field && p.options.some(o => o.value === value)) ? value : null];
    })) as Record<BodyField, string | null>;
  }

  /** An id for a weapon's picker. */
  coatingId(weapon: SpartanCatalogWeapon): string {
    return 'spartan-coating-' + weapon.name.replace(/[^A-Za-z0-9]+/g, '-');
  }

  /** The picked pieces by region key: a control that fills two regions gives each the piece, where that region has it. */
  private armorOf(picked: Record<string, string>): Record<string, string> {
    const regions = this.selectedCore()?.regions ?? [];
    const has = (key: string, piece: string) => regions.some(r => r.key === key && r.pieces.some(p => p.name === piece));
    return Object.fromEntries(this.groups().flatMap(group => {
      const piece = picked[group.id];
      return piece ? group.keys.filter(key => has(key, piece)).map(key => [key, piece]) : [];
    }));
  }

  private syncWeaponCoatings(): void {
    const coatings = this.form.controls.weaponCoatings;
    const chosen = this.profile()?.choice?.weaponCoatings ?? {};
    for (const weapon of this.coatableWeapons().filter(w => !coatings.contains(w.name)))
      coatings.addControl(weapon.name, new FormControl(chosen[weapon.name] ?? '', { nonNullable: true }));
  }

  private syncPieces(): void {
    const armor = this.form.controls.armor;
    for (const group of this.groups().filter(g => !armor.contains(g.id)))
      armor.addControl(group.id, new FormControl(this.seed()[group.keys[0]] ?? '', { nonNullable: true }));
  }
}
