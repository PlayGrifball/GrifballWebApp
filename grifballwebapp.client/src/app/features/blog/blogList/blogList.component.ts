import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { AccountService } from '@core/auth/account.service';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { BlogListStore } from './blogList.store';

@Component({
  selector: 'app-blog-list',
  imports: [DatePipe, RouterLink, MatButtonModule, SkeletonComponent],
  templateUrl: './blogList.component.html',
  styleUrl: './blogList.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [BlogListStore],
})
export class BlogListComponent {
  private readonly store = inject(BlogListStore);
  private readonly account = inject(AccountService);

  readonly posts = this.store.posts;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  /** Commissioners and sysadmins write posts. */
  readonly canWrite = computed(() => this.account.isEventOrganizer() || this.account.isSysAdmin());
}
