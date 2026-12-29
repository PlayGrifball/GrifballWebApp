import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { BidDraftStore } from '../bidDraft/bidDraft.store';
import { TeamBuilderComponent } from '../teamBuilder/teamBuilder.component';
import { DraftBoardComponent } from './draftBoard.component';

@Component({ selector: 'app-team-builder', template: '', changeDetection: ChangeDetectionStrategy.OnPush })
class StubTeamBuilder {
  readonly seasonID = input<unknown>();
  readonly bids = inject(BidDraftStore, { optional: true });
}

describe('DraftBoardComponent', () => {
  it("shows the route's season in the team builder, with a bid draft's store", () => {
    const bids = {};
    TestBed.configureTestingModule({ imports: [DraftBoardComponent] }).overrideComponent(DraftBoardComponent, {
      remove: { imports: [TeamBuilderComponent] },
      add: { imports: [StubTeamBuilder] },
      set: { providers: [{ provide: BidDraftStore, useValue: bids }] },
    });
    const fixture = TestBed.createComponent(DraftBoardComponent);
    fixture.componentRef.setInput('seasonID', '14');
    fixture.detectChanges();

    const builder = fixture.debugElement.query(By.directive(StubTeamBuilder)).componentInstance as StubTeamBuilder;
    expect(builder.seasonID()).toBe('14');
    expect(builder.bids).toBe(bids as BidDraftStore);
  });
});
