import { inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ProfileService } from '@api/services/profile.service';
import { SeasonMatchService } from '@api/services/season-match.service';
import { SeasonService } from '@api/services/season.service';
import { TeamService } from '@api/services/team.service';
import { missingTeam } from '@shared/missingTeam';
import { resourceView } from '@shared/resourceView';
import { StoreInput } from '@shared/storeInput';
import { catchError, map, Observable, of } from 'rxjs';
import { SiteCardKind } from '../richText';

/** What a card shows of its page, and where it goes. */
export interface CardInfo {
  title: string;
  /** The title's second line: a team's season, a match's season. */
  detail: string | null;
  link: string[];
}

/** The page a card is of, read for its name. One per card (the component provides it). */
@Injectable()
export class RichTextCardStore {
  private readonly seasons = inject(SeasonService);
  private readonly teams = inject(TeamService);
  private readonly profiles = inject(ProfileService);
  private readonly matches = inject(SeasonMatchService);

  readonly kind = new StoreInput<SiteCardKind>();
  readonly id = new StoreInput<number>();

  private readonly loaded = resourceView(rxResource({
    params: () => {
      const kind = this.kind.value();
      const id = this.id.value();
      return kind && id ? { kind, id } : undefined;
    },
    // A page that can't be read (gone, or not for this visitor) leaves the card to name it by its number
    stream: ({ params }) => this.read(params.kind, params.id).pipe(catchError(() => of(null))),
  }), null);

  /** The card's page; null while it loads, and when it can't be read. */
  readonly info = this.loaded.value;

  private read(kind: SiteCardKind, id: number): Observable<CardInfo> {
    switch (kind) {
      case 'season':
        return this.seasons.getSeasonName({ seasonID: id }).pipe(map(name => ({ title: name, detail: null, link: ['/season', String(id)] })));
      case 'team':
        return this.teams.team({ teamID: id }).pipe(map(team => ({
          title: team.teamName,
          detail: `${team.season.leagueName} ${team.season.seasonName}`,
          link: ['/season', String(team.season.seasonID), 'team', String(id)],
        })));
      case 'player':
        return this.profiles.getProfileStats({ userID: id }).pipe(map(profile => ({
          title: profile.gamertag ?? profile.displayName ?? `Player ${id}`, detail: null, link: ['/profile', String(id)],
        })));
      case 'match':
        return this.matches.getSeasonMatchPage({ seasonMatchID: id }).pipe(map(match => {
          const home = match.homeTeamName ?? missingTeam(match.isImported, match.homeTeamResult === 'Bye');
          const away = match.awayTeamName ?? missingTeam(match.isImported, match.awayTeamResult === 'Bye');
          return { title: `${home} vs ${away}`, detail: null, link: ['/seasonmatch', String(id)] };
        }));
    }
  }
}
