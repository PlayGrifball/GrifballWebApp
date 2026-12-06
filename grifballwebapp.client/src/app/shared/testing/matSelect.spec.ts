import { ChangeDetectionStrategy, Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { chooseOption, optionLabels, selectedText } from './matSelect';

@Component({
  imports: [MatFormFieldModule, MatSelectModule],
  template: `<mat-form-field><mat-label>Colour</mat-label><mat-select><mat-option value="red">Red</mat-option><mat-option value="blue">Blue</mat-option></mat-select></mat-form-field>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class HostComponent {}

describe('mat-select spec helpers', () => {
  function create() {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    return { fixture, select: (fixture.nativeElement as HTMLElement).querySelector('mat-select')! };
  }

  it('reads the options, and what is picked, nothing until something is', async () => {
    const { fixture, select } = create();

    expect(optionLabels(fixture, select)).toEqual(['Red', 'Blue']);
    expect(await selectedText(fixture, select)).toBe('');
    chooseOption(fixture, select, 'Blue');
    expect(await selectedText(fixture, select)).toBe('Blue');
  });

  it('says which options there are when asked for one that is not among them', () => {
    const { fixture, select } = create();

    expect(() => chooseOption(fixture, select, 'Green')).toThrowError('No option "Green" among: Red, Blue');
  });
});
