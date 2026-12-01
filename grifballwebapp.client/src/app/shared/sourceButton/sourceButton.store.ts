import { computed, inject, Injectable } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import type { SourcePage } from '@api/models';
import { PageSourcesService } from '@api/services/page-sources.service';
import { resourceView } from '../resourceView';
import { StoreInput } from '../storeInput';

/** The page whose sources are asked for: its kind and ID. */
export interface SourceQuery {
  page: SourcePage;
  key: string;
}

/** How many sources a page has: counted only, the rows are the dialog's to load. One per button. */
@Injectable()
export class SourceButtonStore {
  private readonly api = inject(PageSourcesService);

  /** The page asked about (null: none yet): the component's. */
  readonly query = new StoreInput<SourceQuery | null>();

  private readonly count = resourceView(rxResource({
    params: () => this.query.value() ?? undefined,
    stream: ({ params }) => this.api.getPageSources({ page: params.page, key: params.key, take: 0 }),
  }), null);

  /** 0 until counted, and when counting fails: the button then stays away. */
  readonly total = computed(() => this.count.value()?.total ?? 0);
}
