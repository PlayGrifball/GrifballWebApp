import { inject, Injectable } from '@angular/core';
import { StaffActionsService } from '@api/services/staff-actions.service';
import type { PaginationParams } from '@shared/getPaginationResource';

/** The staff audit log's pages: what the table asks for, newest first. One per page (the component provides it). */
@Injectable()
export class AuditLogStore {
  private readonly staffActions = inject(StaffActionsService);

  /** One page of the log, as the table asks for it. */
  readonly request = (params: PaginationParams) => this.staffActions.getStaffActions({
    pageNumber: params.pageNumber,
    pageSize: params.pageSize,
  });
}
