import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { StaffActionDto } from '@api/models';
import { Column, TableComponent } from '@shared/table/table.component';
import { AuditLogStore } from './auditLog.store';

/**
 * The staff audit log (commissioners and sysadmins): what staff changed on the site, newest first, a page at a time. Who
 * links to their profile, and a summary to the page of what changed when it has one.
 */
@Component({
  selector: 'app-audit-log',
  imports: [RouterLink, DatePipe, TableComponent],
  templateUrl: './auditLog.component.html',
  styleUrl: './auditLog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [AuditLogStore],
})
export class AuditLogComponent {
  private readonly store = inject(AuditLogStore);

  readonly request = this.store.request;

  /** Who and the summary are templates (links), by their index in the page's templates. */
  readonly columns: Column<StaffActionDto>[] = [
    { columnDef: 'occurredAt', header: 'When', cell: row => row.occurredAt, template: 0, isSortable: false },
    { columnDef: 'actor', header: 'Who', cell: row => row.actorName ?? `User ${row.actorUserID}`, template: 1, isSortable: false },
    { columnDef: 'action', header: 'Action', cell: row => row.action, isSortable: false },
    { columnDef: 'summary', header: 'Summary', cell: row => row.summary, template: 2, isSortable: false },
  ];

  readonly displayedColumns = this.columns.map(c => c.columnDef);
}
