import { Pipe, PipeTransform } from '@angular/core';
import { formatLeagueTime } from './leagueTimeZone';

/** An API instant in league time: `{{ event.startsAt | leagueTime:'LLL d, y, h:mm a ZZZZ' }}` (Luxon's tokens). */
@Pipe({ name: 'leagueTime' })
export class LeagueTimePipe implements PipeTransform {
  transform(value: string, format: string): string {
    return formatLeagueTime(value, format);
  }
}
