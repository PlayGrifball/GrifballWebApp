import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SpartanPickerComponent } from './spartanPicker.component';

describe('SpartanPickerComponent', () => {
  let fixture: ComponentFixture<SpartanPickerComponent>;
  let picked: string[];
  let touched: number;

  const many = Array.from({ length: 9 }, (_, i) => ({ value: `v${i}`, name: `Piece ${i}`, image: i === 1 ? '/api/spartan/items/1/image' : null }));
  const el = () => fixture.nativeElement as HTMLElement;
  const trigger = () => el().querySelector<HTMLButtonElement>('.picker-trigger')!;
  const options = () => Array.from(el().querySelectorAll<HTMLButtonElement>('.picker-option'));

  beforeEach(() => {
    fixture = TestBed.createComponent(SpartanPickerComponent);
    fixture.componentRef.setInput('inputId', 'spartan-helmet');
    fixture.componentRef.setInput('label', 'Helmet');
    fixture.componentRef.setInput('options', many);
    picked = [];
    touched = 0;
    fixture.componentInstance.registerOnChange(v => picked.push(v));
    fixture.componentInstance.registerOnTouched(() => touched++);
    fixture.detectChanges();
  });

  it('shows the pick with its picture, or what picking nothing means', () => {
    expect(trigger().textContent).toContain('Default');
    fixture.componentInstance.writeValue('v1');
    fixture.detectChanges();
    expect(trigger().textContent).toContain('Piece 1');
    expect(trigger().querySelector('img')!.getAttribute('src')).toBe('/api/spartan/items/1/image');
    fixture.componentInstance.writeValue(null);
    fixture.detectChanges();
    expect(trigger().textContent).toContain('Default');
  });

  it('opens into every option, and picking one tells the form and closes', () => {
    trigger().click();
    fixture.detectChanges();
    expect(options()).toHaveSize(10);
    expect(trigger().getAttribute('aria-expanded')).toBe('true');
    options()[2].click();
    fixture.detectChanges();
    expect(picked).toEqual(['v1']);
    expect(touched).toBe(1);
    expect(options()).toHaveSize(0);
  });

  it('narrows the options by name, and says when none match', () => {
    trigger().click();
    fixture.detectChanges();
    const search = el().querySelector<HTMLInputElement>('input[type=search]')!;
    search.value = 'piece 7';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(options().map(o => o.dataset['value'])).toEqual(['', 'v7']);
    search.value = 'zebra';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(el().textContent).toContain('Nothing is called that.');
  });

  it('closes on Escape, and offers no search for a short list', () => {
    fixture.componentRef.setInput('options', many.slice(0, 2));
    trigger().click();
    fixture.detectChanges();
    expect(el().querySelector('input[type=search]')).toBeNull();
    el().querySelector('.picker-panel')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(el().querySelector('.picker-panel')).toBeNull();
  });

  it('does not let Enter in the search box send the form around it', () => {
    trigger().click();
    fixture.detectChanges();
    const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true, bubbles: true });
    el().querySelector('input[type=search]')!.dispatchEvent(enter);
    expect(enter.defaultPrevented).toBeTrue();
  });

  it('closes on Escape from the button that opened it', () => {
    trigger().click();
    fixture.detectChanges();
    trigger().dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(el().querySelector('.picker-panel')).toBeNull();
  });

  it('says a list with nothing in it is still being collected, not that nothing matches', () => {
    fixture.componentRef.setInput('options', []);
    trigger().click();
    fixture.detectChanges();
    expect(el().textContent).toContain('still being collected from Halo');
    expect(el().textContent).not.toContain('Nothing is called that.');
  });

  it('can be disabled', () => {
    fixture.componentInstance.setDisabledState(true);
    fixture.detectChanges();
    expect(trigger().disabled).toBeTrue();
  });
});
