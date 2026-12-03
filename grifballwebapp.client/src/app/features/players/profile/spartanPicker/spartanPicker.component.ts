import { ChangeDetectionStrategy, Component, computed, ElementRef, inject, input, signal } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import type { PickerOption } from '../profileSpartan/spartanOptions';

/** A choice among things that look different: the pick with its picture, opening into a searchable grid of pictures and names. A form control. */
@Component({
  selector: 'app-spartan-picker',
  templateUrl: './spartanPicker.component.html',
  styleUrl: './spartanPicker.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: SpartanPickerComponent, multi: true }],
})
export class SpartanPickerComponent implements ControlValueAccessor {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly inputId = input.required<string>();
  readonly label = input.required<string>();
  readonly options = input.required<PickerOption[]>();
  /** What picking nothing means. */
  readonly emptyLabel = input('Default');

  readonly value = signal('');
  readonly disabled = signal(false);
  readonly open = signal(false);
  readonly search = signal('');

  readonly selected = computed(() => this.options().find(o => o.value === this.value()));
  readonly shown = computed(() => {
    const wanted = this.search().trim().toLowerCase();
    return wanted ? this.options().filter(o => o.name.toLowerCase().includes(wanted)) : this.options();
  });
  /** Whether a search box is worth its room. */
  readonly searchable = computed(() => this.options().length > 8);

  private changed: (value: string) => void = () => undefined;
  private touched: () => void = () => undefined;

  writeValue(value: string | null): void {
    this.value.set(value ?? '');
  }

  registerOnChange(fn: (value: string) => void): void {
    this.changed = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.touched = fn;
  }

  setDisabledState(disabled: boolean): void {
    this.disabled.set(disabled);
  }

  toggle(): void {
    this.search.set('');
    this.open.update(open => !open);
    this.touched();
  }

  choose(value: string): void {
    this.value.set(value);
    this.changed(value);
    this.close();
  }

  escape(): void {
    if (this.open())
      this.close();
  }

  /** Closes the grid and gives the focus back to what opened it. */
  close(): void {
    this.open.set(false);
    this.host.nativeElement.querySelector<HTMLButtonElement>('.picker-trigger')?.focus();
  }
}
