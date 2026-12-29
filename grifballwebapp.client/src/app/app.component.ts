import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, OnDestroy, OnInit, PLATFORM_ID, afterRenderEffect, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { isPlatformBrowser, Location } from '@angular/common';
import { ToolbarComponent } from './core/layout/toolbar/toolbar.component';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MediaMatcher } from '@angular/cdk/layout';
import { SideBarDto } from './core/layout/sidebarDto';
import { AccountService } from './core/auth/account.service';
import { AppStore } from './app.store';
import { ThemingService } from './core/layout/theming.service';
import { ThemePersistence } from './core/layout/themePersistence.service';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { StaffArea, StaffNavComponent } from './core/layout/staffNav/staffNav.component';
import { SiteFooterComponent } from './core/layout/siteFooter/siteFooter.component';
import { AppLog } from '@core/telemetry/appLog';
import { FlipyapComponent } from './features/chat/flipyap/flipyap.component';

/** Room taken in the toolbar by the menu button when it is shown (52px button - 24px horizontal margins + up to 28px bar gap). */
export const MENU_BUTTON_WIDTH = 56;

/** The space between two links in the toolbar: .toolbar-links' gap (app.component.css). */
export const NAV_LINK_GAP = 4;

@Component({
    selector: 'app-root',
    imports: [
        RouterLink,
        RouterLinkActive,
        MatSidenavModule,
        RouterOutlet,
        ToolbarComponent,
        MatButtonModule,
        MatIconModule,
        SiteFooterComponent,
        StaffNavComponent,
        FlipyapComponent,
    ],
    templateUrl: './app.component.html',
    styleUrl: './app.component.css',
    changeDetection: ChangeDetectionStrategy.OnPush,
    providers: [AppStore],
})
export class AppComponent implements OnDestroy, OnInit, AfterViewInit {
  private readonly log = inject(AppLog);
  accountService = inject(AccountService);
  private readonly store = inject(AppStore);
  private themingService = inject(ThemingService);
  /** In a browser, not rendering on the server: the window, its size and the theme are only there. */
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  readonly mobileQuery = inject(MediaMatcher).matchMedia('(max-width: 720px)');
  // Resize events come many times a frame: measure at most once per animation frame.
  private resizeFrame: number | null = null;
  private readonly onResize = () => {
    if (this.resizeFrame !== null)
      return;
    this.resizeFrame = requestAnimationFrame(() => {
      this.resizeFrame = null;
      this.measureToolbar();
    });
  };
  // Crossing the mobile breakpoint changes the layout even without a window resize (e.g. zoom).
  private readonly onMobileChange = () => this.measureToolbar();
  // The links' room changes without a window resize too: signing in swaps the Login button for the
  // (wider) user chip, and the user's name can arrive later. The bar is measured whenever it changes size.
  private readonly toolbarLinks = viewChild<ElementRef<HTMLElement>>('toolbarLinks');
  private resizeObserver: ResizeObserver | null = null;
  private destroyed = false;

  // Layout inputs, measured from the DOM after rendering (when the links change) and on every resize.
  private readonly isMobile = signal(false);
  private readonly toolbarWidth = signal(0);
  private readonly linkWidths = signal(new Map<string, number>());

  private readonly isStaff = computed(() => this.accountService.isEventOrganizer() || this.accountService.isSysAdmin());
  private readonly router = inject(Router);
  /** The staff area the page shown is in (its route's data), if any: that area's menu goes beside it. */
  private readonly location = inject(Location);
  private readonly pageArea = toSignal(this.router.events.pipe(
    filter(event => event instanceof NavigationEnd),
    startWith(null),
    map(event => {
      // Before the first navigation is done there is no route yet, but the server's page has the menu already: go by the
      // address, or taking that page over (hydration) would drop the menu and draw it again. The first part of a staff
      // page's address is its area's alone.
      if (event === null) {
        const first = this.location.path().split(/[/?]/)[1];
        return this.router.config.find(r => r.path?.split('/')[0] === first)?.data?.['staffArea'] as StaffArea | undefined;
      }
      let route = this.router.routerState.snapshot.root;
      while (route.firstChild)
        route = route.firstChild;
      return route.data['staffArea'] as StaffArea | undefined;
    })));
  readonly staffArea = computed(() => this.isStaff() ? this.pageArea() : undefined);

  readonly navLinks = signal<SideBarDto[]>([
    { title: "Home", path: "", show: computed(() => true) },
    { title: "Seasons", path: "/seasons", show: computed(() => true) },
    { title: "Leaderboards", path: "/leaderboards", show: computed(() => true) },
    { title: "Late League", path: "/late-league", show: computed(() => true) },
    { title: "Blog", path: "/blog", show: computed(() => true) },
    // The staff's two areas, whose own menus have the rest (StaffNavComponent)
    { title: "Commissioner", path: "/commissioner-dashboard", show: computed(() => this.isStaff()) },
    { title: "SysAdmin", path: "/sysadmin", show: computed(() => this.accountService.isSysAdmin()) },
    // On its own, in neither area
    { title: "Excel Exporter", path: "/excel", show: computed(() => this.isStaff()) },
  ]);

  // Recomputed whenever the links change (e.g. "Current Season" arriving) or the toolbar is resized.
  private readonly toolbarLayout = computed(() => this.layoutToolbarLinks(this.navLinks(), this.isMobile(), this.toolbarWidth(), this.linkWidths()));
  readonly visibleNavLinks = computed(() => this.toolbarLayout().visible);
  readonly overflowNavLinks = computed(() => this.toolbarLayout().overflow);
  /** The sidenav (and its menu button) is only needed for links that do not fit in the toolbar. */
  readonly showMenu = computed(() => this.overflowNavLinks().length > 0);

  // The theme is set on the document in the browser; the server renders the stylesheet's colors.
  setTheme = this.isBrowser && effect(() => {
    this.themingService.setEra(this.themingService.era());
    this.themingService.setFont(this.themingService.font());
    this.themingService.setPrimaryShade(this.themingService.primary());
    this.themingService.setSecondaryShade(this.themingService.secondary());
    this.themingService.setTertiaryShade(this.themingService.tertiary());
    this.themingService.setNeutralShade(this.themingService.neutral());
    this.themingService.setNeutralVariantShade(this.themingService.neutralVariant());
    this.themingService.setErrorShade(this.themingService.error());
  });

  constructor() {
    // The player's saved theme goes on the site from the first render, and every change is saved
    inject(ThemePersistence);

    // Measuring touches the DOM, so it happens after rendering, never inside the computed layout.
    // Signing in or out swaps the header's Login button for the user chip (or back) and changes which
    // links show, so the bar is measured again once that has rendered.
    afterRenderEffect(() => {
      this.navLinks();
      this.accountService.isLoggedIn();
      this.accountService.displayName();
      untracked(() => this.measureToolbar());
    });
  }

  ngOnInit(): void {
    this.store.loadCurrentSeason(seasonID => {
      const sideBarDto = {
        title: "Current Season",
        path: "/season/" + seasonID,
        show: computed(() => true),
      };
      // Right after Home: it is the page most people come for.
      this.navLinks.update(links => [links[0], sideBarDto, ...links.slice(1)]);
    });
  }

  ngAfterViewInit(): void {
    if (!this.isBrowser)
      return;
    window.addEventListener('resize', this.onResize);
    this.mobileQuery.addEventListener('change', this.onMobileChange);
    const links = this.toolbarLinks()?.nativeElement;
    if (links && typeof ResizeObserver !== 'undefined') {
      this.resizeObserver = new ResizeObserver(this.onResize);
      this.resizeObserver.observe(links);
    }
    // The links are first measured in the fallback font; measure again once the web fonts are in.
    void document.fonts?.ready.then(() => {
      if (!this.destroyed)
        this.measureToolbar();
    });
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    if (!this.isBrowser)
      return;
    window.removeEventListener('resize', this.onResize);
    this.mobileQuery.removeEventListener('change', this.onMobileChange);
    this.resizeObserver?.disconnect();
    if (this.resizeFrame !== null)
      cancelAnimationFrame(this.resizeFrame);
  }

  private measureToolbar(): void {
    this.isMobile.set(this.mobileQuery.matches);
    // The room the links would have without the menu button, so the layout does not depend on itself.
    const width = document.querySelector('.toolbar-links')?.clientWidth || 0;
    this.toolbarWidth.set(width + (untracked(this.showMenu) ? MENU_BUTTON_WIDTH : 0));
    this.linkWidths.set(new Map(this.navLinks().map(nav => [nav.title, this.getLinkWidth(nav.title)])));
  }

  private layoutToolbarLinks(navLinks: SideBarDto[], isMobile: boolean, toolbarWidth: number, linkWidths: Map<string, number>): { visible: SideBarDto[], overflow: SideBarDto[] } {
    if (isMobile) {
      return { visible: [], overflow: navLinks.filter(nav => nav.show()) };
    }

    // Links this user may not see take no room.
    const shown = navLinks.filter(nav => nav.show());
    const width = (nav: SideBarDto) => linkWidths.get(nav.title) ?? 0;
    // When some links overflow, the menu button that opens them takes room from the others.
    // The links and the gaps between them.
    const total = shown.reduce((sum, nav) => sum + width(nav), 0) + Math.max(shown.length - 1, 0) * NAV_LINK_GAP;
    const room = total < toolbarWidth ? toolbarWidth : toolbarWidth - MENU_BUTTON_WIDTH;

    let usedWidth = 0;
    const visible: SideBarDto[] = [];
    const overflow: SideBarDto[] = [];

    for (const nav of shown) {
      // Each link after the first also takes the gap before it.
      const linkWidth = width(nav) + (visible.length > 0 ? NAV_LINK_GAP : 0);
      if (usedWidth + linkWidth < room) {
        visible.push(nav);
        usedWidth += linkWidth;
      } else {
        overflow.push(nav);
      }
    }

    return { visible, overflow };
  }

  private getLinkWidth(title: string): number {
    const hiddenLink = document.getElementById('hidden');
    if (!hiddenLink) {
      this.log.warn('Toolbar: the hidden link used to measure links is missing');
      return 0;
    }
    hiddenLink.innerText = title;
    // Rounded up: offsetWidth rounds a fractional width down as often as up.
    return Math.ceil(hiddenLink.getBoundingClientRect?.().width ?? hiddenLink.offsetWidth);
  }
}
