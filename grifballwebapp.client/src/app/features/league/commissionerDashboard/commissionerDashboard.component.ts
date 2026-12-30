import { Component, OnChanges, OnInit, ChangeDetectionStrategy, computed, inject, input, DestroyRef, ElementRef, SimpleChanges, viewChild } from '@angular/core';
import { TitleCasePipe } from '@angular/common';
import { Router, RouterLink, UrlTree } from '@angular/router';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTableModule } from '@angular/material/table';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatBadgeModule } from '@angular/material/badge';
import { MatDialogModule, MatDialog } from '@angular/material/dialog';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ProcessRescheduleDialogComponent } from './processRescheduleDialog/processRescheduleDialog.component';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { CommissionerDashboardDto, RescheduleDto, SeasonStage } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { rosterChangeText } from '../season/team/rosterStaff/rosterChangeText';
import { CommissionerDashboardStore } from './commissionerDashboard.store';

export type { CommissionerDashboardDto, RescheduleDto };

const STAGES: Record<SeasonStage, string> = {
  Upcoming: 'Upcoming',
  SignupsOpen: 'Signups open',
  Drafting: 'Draft',
  RegularSeason: 'Regular season',
  Playoffs: 'Playoffs',
  Ended: 'Ended',
};

/** The lists under the tabs, by their ?list=, in the tabs' order. */
const LISTS = ['reschedules', 'overdue'] as const;

/**
 * Where staff run a season from: its stage, counts and checklist, what waits for them in every season, the reschedules and
 * overdue matches, and staff's latest changes. The season (?seasonID=) and the open list (?list=) are in the URL.
 */
@Component({
  selector: 'app-commissioner-dashboard',
  imports: [
    RouterLink,
    MatTabsModule,
    MatTableModule,
    MatButtonModule,
    MatIconModule,
    MatBadgeModule,
    MatDialogModule,
    MatTooltipModule,
    MatFormFieldModule,
    MatSelectModule,
    TitleCasePipe,
    SkeletonComponent,
  ],
  templateUrl: './commissionerDashboard.component.html',
  styleUrls: ['./commissionerDashboard.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [CommissionerDashboardStore],
})
export class CommissionerDashboardComponent implements OnInit, OnChanges {
  private readonly store = inject(CommissionerDashboardStore);
  private dialog = inject(MatDialog);
  private destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);

  /** The ?seasonID= and ?list= query parameters. */
  readonly seasonID = input<string>();
  readonly list = input<string>();
  private readonly lists = viewChild('lists', { read: ElementRef<HTMLElement> });
  readonly openTab = computed(() => Math.max(0, LISTS.findIndex(list => list === this.list())));

  readonly dashboardData = this.store.dashboardData;
  readonly loading = this.store.loading;
  readonly error = this.store.error;

  readonly rosterChangeText = rosterChangeText;

  rescheduleDisplayedColumns: string[] = ['match', 'originalTime', 'newTime', 'requestedBy', 'reason', 'requestedAt', 'process', 'thread'];
  overdueDisplayedColumns: string[] = ['match', 'scheduledTime', 'hoursOverdue', 'severity'];

  ngOnInit(): void {
    this.store.show(this.askedSeasonID());
  }

  ngOnChanges(changes: SimpleChanges): void {
    // The first is ngOnInit's; after it, another season was picked (or the browser went back to one)
    if (changes['seasonID'] && !changes['seasonID'].firstChange)
      this.store.show(this.askedSeasonID());
  }

  private askedSeasonID(): number | undefined {
    return Number(this.seasonID()) || undefined;
  }

  stageName(stage: SeasonStage): string {
    return STAGES[stage];
  }

  pickSeason(seasonID: number): void {
    void this.router.navigate([], { queryParams: { seasonID }, queryParamsHandling: 'merge' });
  }

  /** The tab opened, kept in the URL so a link can open it. */
  openList(tab: number): void {
    if (tab !== this.openTab())
      void this.router.navigate([], { queryParams: { list: LISTS[tab] }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** The links parsed, each once: a template binding needs the same object on every check. */
  private readonly urls = new Map<string, UrlTree>();

  /** A link of the API's (a path, with its query), as routerLink takes it. */
  toUrl(link: string): UrlTree {
    let url = this.urls.get(link);
    if (!url) {
      url = this.router.parseUrl(link);
      this.urls.set(link, url);
    }
    return url;
  }

  /** An item of the dashboard's own lists opens one further down the page: bring it into view. */
  showLists(link: string): void {
    if (link.startsWith('/commissioner-dashboard'))
      this.lists()?.nativeElement.scrollIntoView({ block: 'start' });
  }

  loadDashboardData(): void {
    this.store.load();
  }

  formatDateTime(dateStr?: string | null): string {
    if (!dateStr) return 'Not scheduled';
    return new Date(dateStr).toLocaleString();
  }

  getOverdueSeverity(hoursOverdue: number): string {
    if (hoursOverdue > 72) return 'critical';
    if (hoursOverdue > 48) return 'warning';
    return 'normal';
  }

  getOverdueSeverityColor(hoursOverdue: number): string {
    if (hoursOverdue > 72) return 'warn';
    if (hoursOverdue > 48) return 'accent';
    return 'primary';
  }

  openProcessRescheduleDialog(reschedule: RescheduleDto): void {
    const dialogRef = this.dialog.open(ProcessRescheduleDialogComponent, {
      width: '600px',
      data: reschedule
    });

    dialogRef.afterClosed()
    .pipe(takeUntilDestroyed(this.destroyRef))
    .subscribe(result => {
      if (result) {
        this.loadDashboardData(); // Refresh data after processing
      }
    });
  }

  createDiscordThread(reschedule: RescheduleDto): void {
    this.store.createDiscordThread(reschedule.matchRescheduleID);
  }
}
