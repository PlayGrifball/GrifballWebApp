import type { ComponentFixture } from '@angular/core/testing';

// A mat-select as a spec drives it: opened, read and picked from as a user does, synchronously. (Material's
// MatSelectHarness waits for the app to be stable, which a request still unanswered keeps it from.)

/** Opens a mat-select's list and gives its options. */
export function openSelect(fixture: ComponentFixture<unknown>, select: Element): HTMLElement[] {
  select.querySelector<HTMLElement>('.mat-mdc-select-trigger')!.click();
  fixture.detectChanges();
  // The last of them: a list just closed can still be on its way out
  return Array.from(Array.from(document.querySelectorAll(`#${select.id}-panel`)).at(-1)!.querySelectorAll<HTMLElement>('mat-option'));
}

/** Closes an open list, picking nothing (Alt+Up). */
function closeSelect(fixture: ComponentFixture<unknown>, select: Element): void {
  const panel = Array.from(document.querySelectorAll(`#${select.id}-panel`)).at(-1)!;
  panel.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', keyCode: 38, altKey: true, bubbles: true }));
  fixture.detectChanges();
}

const textOf = (element: Element) => element.textContent!.trim();

/** What a mat-select offers, in order. */
export function optionLabels(fixture: ComponentFixture<unknown>, select: Element): string[] {
  const labels = openSelect(fixture, select).map(textOf);
  closeSelect(fixture, select);
  return labels;
}

/** Picks the option that reads `label`. */
export function chooseOption(fixture: ComponentFixture<unknown>, select: Element, label: string): void {
  const options = openSelect(fixture, select);
  const option = options.find(o => textOf(o) === label);
  if (!option)
    throw new Error(`No option "${label}" among: ${options.map(textOf).join(', ')}`);
  option.click();
  fixture.detectChanges();
}

/** What a mat-select shows as picked; '' for nothing. */
export async function selectedText(fixture: ComponentFixture<unknown>, select: Element): Promise<string> {
  // The list takes its value up a task after its options are drawn
  await new Promise(resolve => setTimeout(resolve));
  fixture.detectChanges();
  return select.querySelector('.mat-mdc-select-value-text')?.textContent!.trim() ?? '';
}
