import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import type { BlogPostDto } from '@api/models';
import { SkeletonComponent } from '@shared/skeleton/skeleton.component';
import { RichTextEditorComponent } from '../richTextEditor/richTextEditor.component';
import { BlogEditorStore } from './blogEditor.store';

/** The route's post ID; none on /blog/new. */
function optionalID(value: string | number | undefined): number | undefined {
  return value === undefined || value === '' ? undefined : Number(value);
}

/** Writing a post: its title and text, saved as a draft until it is published. */
@Component({
  selector: 'app-blog-editor',
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, SkeletonComponent, RichTextEditorComponent],
  templateUrl: './blogEditor.component.html',
  styleUrl: './blogEditor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [BlogEditorStore],
  // Closing or reloading the tab with unsaved writing asks first
  host: { '(window:beforeunload)': 'beforeUnload($event)' },
})
export class BlogEditorComponent {
  private readonly store = inject(BlogEditorStore);
  private readonly router = inject(Router);

  readonly blogPostID = input<number | undefined, string | number | undefined>(undefined, { transform: optionalID });

  readonly post = this.store.post;
  readonly firstLoad = this.store.firstLoad;
  readonly failed = this.store.failed;
  readonly missing = this.store.missing;
  readonly busy = this.store.busy;
  readonly error = this.store.error;
  readonly uploadImage = this.store.uploadImage;
  readonly isNew = computed(() => this.blogPostID() === undefined);
  /** There is something to write in: a new post, or the one asked for has loaded. */
  readonly ready = computed(() => this.isNew() || this.post() !== null);

  private readonly editor = viewChild(RichTextEditorComponent);
  /** An image is on its way into the text: saving now would leave it out. */
  readonly uploading = computed(() => (this.editor()?.uploading() ?? 0) > 0);

  readonly title = new FormControl('', { nonNullable: true });
  /** The editor's document, once it has changed it. */
  private content: string | null = null;
  /** Counts the changes, so a save knows whether more were made while it was on its way. */
  private readonly changes = signal(0);
  private readonly saved = signal(0);
  readonly unsaved = computed(() => this.changes() !== this.saved());

  constructor() {
    this.store.blogPostID.use(this.blogPostID);
    this.title.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.changed());
    // The title starts as the post's, and is the writer's from then on. Another post (from one edit page to another)
    // starts over.
    let shown: number | undefined | null = null;
    let filled = false;
    effect(() => {
      const blogPostID = this.blogPostID();
      const post = this.post();
      untracked(() => {
        if (blogPostID !== shown) {
          if (shown !== null)
            this.startOver();
          shown = blogPostID;
          filled = false;
        }
        if (!filled && blogPostID !== undefined && post?.blogPostID === blogPostID) {
          filled = true;
          this.title.setValue(post.title, { emitEvent: false });
        }
      });
    });
  }

  private startOver(): void {
    this.title.setValue('', { emitEvent: false });
    this.content = null;
    this.changes.set(0);
    this.saved.set(0);
  }

  contentChanged(content: string): void {
    this.content = content;
    this.changed();
  }

  /** Saves the title and text. A new post's page becomes its edit page. */
  save(): void {
    this.write(false, post => {
      if (this.isNew())
        void this.router.navigate(['/blog', post.blogPostID, 'edit'], { replaceUrl: true });
    });
  }

  /** Saves, publishes and shows the post. */
  publish(): void {
    this.write(true, post => void this.router.navigate(['/blog', post.blogPostID]));
  }

  unpublish(post: BlogPostDto): void {
    this.store.unpublish(post.blogPostID);
  }

  delete(post: BlogPostDto): void {
    if (!window.confirm(`Delete "${post.title}"? This can't be undone.`))
      return;
    this.store.delete(post.blogPostID, () => {
      this.saved.set(this.changes());
      void this.router.navigate(['/blog']);
    });
  }

  /** The route's guard: leaving with unsaved writing, or an image on its way, asks first. */
  canLeave(): boolean {
    return !(this.unsaved() || this.uploading()) || window.confirm('Leave without saving your changes?');
  }

  beforeUnload(event: BeforeUnloadEvent): void {
    if (this.unsaved() || this.uploading())
      event.preventDefault();
  }

  private changed(): void {
    this.changes.update(n => n + 1);
  }

  private write(publish: boolean, done: (post: BlogPostDto) => void): void {
    const version = this.changes();
    const content = this.content ?? this.post()?.content ?? '';
    this.store.save({ title: this.title.value, content }, publish, () => this.saved.set(version), done);
  }
}
