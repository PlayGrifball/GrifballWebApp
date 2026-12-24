import { HudColors, withAlpha } from '@shared/charts/hudColors';
import { looseBallAt, momentsAt, PlayerMoment, Replay, ReplayCourt } from './replayFile';

/** How the court sits on the canvas: feet to pixels, x to the right and y up the page. */
export interface CourtView {
  /** Pixels a foot. */
  scale: number,
  /** The canvas pixel of the court's (0, 0). */
  originX: number,
  originY: number,
}

/** What the viewer draws beside the players themselves. */
export interface CourtOptions {
  names: boolean,
  trails: boolean,
  /** The player picked in the list, drawn larger; null for none. */
  selected: number | null,
}

/** Space left around the court, in pixels. */
export const courtPadding = 18;
/** How long a player's trail is, in seconds, and how many points it is drawn with. */
const trailSeconds = 1.2;
const trailPoints = 6;
/** Below this many pixels a foot (a phone) names overlap: only the picked player's and the ball carrier's are drawn. */
export const namesFromScale = 1.6;
/** How long a death's mark stays, in seconds. */
const deathSeconds = 3;

/** The court's width over its height: what the canvas keeps as its own shape. */
export function courtAspect(replay: Replay): number {
  const { minX, minY, maxX, maxY } = replay.bounds;
  const height = maxY - minY;
  return height > 0 ? (maxX - minX) / height : 4 / 3;
}

/** The largest court that fits a canvas of this size, centered. */
export function fitCourt(replay: Replay, width: number, height: number): CourtView {
  const { minX, minY, maxX, maxY } = replay.bounds;
  const courtWidth = Math.max(1, maxX - minX);
  const courtHeight = Math.max(1, maxY - minY);
  const scale = Math.max(0.01, Math.min((width - 2 * courtPadding) / courtWidth, (height - 2 * courtPadding) / courtHeight));
  return {
    scale,
    originX: width / 2 - ((minX + maxX) / 2) * scale,
    originY: height / 2 + ((minY + maxY) / 2) * scale,
  };
}

/** A court position (feet) as a canvas pixel. */
export function toCanvas(view: CourtView, x: number, y: number): [number, number] {
  return [view.originX + x * view.scale, view.originY - y * view.scale];
}

/**
 * The colors of the game's teams, by team ID (the film's and the match's own): the first, Eagle, is blue, and the second, Cobra,
 * red. The court's scoreboard has them so, each team's banner beside its score, and everything else in a replay follows it.
 */
export const teamHues = ['blue', 'red'] as const;

/** A team's color: that of its banner on the court's scoreboard (teamHues); someone on no team has none. */
export function teamColor(colors: HudColors, team: number | null): string {
  return team === 0 || team === 1 ? colors[teamHues[team]] : colors.muted;
}

/** A marker's radius for a court drawn at this scale: about a Spartan's reach, never too small to see. */
export function markerRadius(view: CourtView): number {
  return Math.max(6, Math.min(13, view.scale * 3.2));
}

/** The court's own marks: each team's goal in its color, and where the ball starts. */
function drawMarks(ctx: CanvasRenderingContext2D, view: CourtView, court: ReplayCourt, colors: HudColors): void {
  for (const goal of court.goals) {
    const [x, y] = toCanvas(view, goal.x, goal.y);
    const radius = Math.max(7, goal.radius * view.scale);
    ctx.fillStyle = withAlpha(teamColor(colors, goal.team), 0.45);
    ctx.strokeStyle = teamColor(colors, goal.team);
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.arc(x, y, radius, 0, 2 * Math.PI);
    ctx.fill();
    ctx.stroke();
  }
  if (court.ball) {
    const [x, y] = toCanvas(view, court.ball.x, court.ball.y);
    ctx.strokeStyle = withAlpha(colors.gold, 0.7);
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    ctx.arc(x, y, Math.max(5, view.scale * 3), 0, 2 * Math.PI);
    ctx.stroke();
  }
}

function drawFloor(ctx: CanvasRenderingContext2D, view: CourtView, replay: Replay, colors: HudColors): void {
  const { minX, minY, maxX, maxY } = replay.bounds;
  const [left, top] = toCanvas(view, minX, maxY);
  const [right, bottom] = toCanvas(view, maxX, minY);
  ctx.fillStyle = colors.surface;
  ctx.strokeStyle = colors.border;
  ctx.lineWidth = 2;
  ctx.beginPath();
  ctx.rect(left, top, right - left, bottom - top);
  ctx.fill();
  ctx.stroke();

  // The halves, and where the ball starts
  const [midX] = toCanvas(view, (minX + maxX) / 2, 0);
  const [, midY] = toCanvas(view, 0, (minY + maxY) / 2);
  ctx.strokeStyle = colors.hairline;
  ctx.lineWidth = 1.5;
  ctx.beginPath();
  ctx.moveTo(midX, top);
  ctx.lineTo(midX, bottom);
  ctx.stroke();
  ctx.beginPath();
  ctx.arc(midX, midY, Math.max(8, view.scale * 14), 0, 2 * Math.PI);
  ctx.stroke();

  // Each team's end, tinted its color, when the film tells whose is which
  if (replay.lowEnd !== null) {
    const band = Math.max(4, view.scale * 6);
    ctx.fillStyle = withAlpha(teamColor(colors, replay.lowEnd), 0.28);
    ctx.fillRect(left, top, band, bottom - top);
    ctx.fillStyle = withAlpha(teamColor(colors, 1 - replay.lowEnd), 0.28);
    ctx.fillRect(right - band, top, band, bottom - top);
  }
}

function drawTrail(ctx: CanvasRenderingContext2D, view: CourtView, replay: Replay, tick: number, moment: PlayerMoment, color: string): void {
  const step = (trailSeconds * replay.tickRate) / trailPoints;
  ctx.strokeStyle = withAlpha(color, 0.45);
  ctx.lineWidth = Math.max(2, markerRadius(view) * 0.45);
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  ctx.beginPath();
  const [x, y] = toCanvas(view, moment.x, moment.y);
  ctx.moveTo(x, y);
  for (let i = 1; i <= trailPoints; i++) {
    const past = momentsAt(replay, tick - i * step).find(m => m.player.id === moment.player.id);
    // The trail stops where this life began
    if (!past) break;
    const [px, py] = toCanvas(view, past.x, past.y);
    ctx.lineTo(px, py);
  }
  ctx.stroke();
}

function drawPlayer(ctx: CanvasRenderingContext2D, view: CourtView, moment: PlayerMoment, colors: HudColors, options: CourtOptions): void {
  const color = teamColor(colors, moment.player.team);
  const selected = options.selected === moment.player.id;
  const radius = markerRadius(view) * (selected ? 1.25 : 1);
  const [x, y] = toCanvas(view, moment.x, moment.y);

  if (moment.yaw !== null) {
    // A wedge the way they aim (the canvas's y runs down the page)
    const aim = -moment.yaw;
    ctx.fillStyle = withAlpha(color, 0.5);
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.arc(x, y, radius * 2.1, aim - 0.42, aim + 0.42);
    ctx.closePath();
    ctx.fill();
  }
  if (moment.hasBall) {
    ctx.strokeStyle = colors.gold;
    ctx.lineWidth = 3;
    ctx.beginPath();
    ctx.arc(x, y, radius + 4, 0, 2 * Math.PI);
    ctx.stroke();
  }
  ctx.fillStyle = color;
  ctx.strokeStyle = selected ? colors.heading : colors.surface;
  ctx.lineWidth = selected ? 2.5 : 1.5;
  ctx.beginPath();
  ctx.arc(x, y, radius, 0, 2 * Math.PI);
  ctx.fill();
  ctx.stroke();

  if (selected || (options.names && (view.scale >= namesFromScale || moment.hasBall))) {
    ctx.font = `600 ${Math.max(12, Math.round(radius * 1.25))}px ${colors.font}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    ctx.lineWidth = 3;
    ctx.strokeStyle = withAlpha(colors.surface, 0.9);
    ctx.strokeText(moment.player.name, x, y - radius - 4);
    ctx.fillStyle = colors.heading;
    ctx.fillText(moment.player.name, x, y - radius - 4);
  }
}

function drawDeaths(ctx: CanvasRenderingContext2D, view: CourtView, replay: Replay, tick: number, colors: HudColors): void {
  const from = tick - deathSeconds * replay.tickRate;
  for (const kill of replay.kills) {
    if (kill.tick > tick || kill.tick <= from || !kill.at) continue;
    const victim = replay.players.find(p => p.id === kill.victim);
    const fade = 1 - (tick - kill.tick) / (deathSeconds * replay.tickRate);
    const [x, y] = toCanvas(view, kill.at[0], kill.at[1]);
    const arm = markerRadius(view) * 0.8;
    ctx.strokeStyle = withAlpha(teamColor(colors, victim?.team ?? null), 0.85 * fade);
    ctx.lineWidth = 3;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(x - arm, y - arm);
    ctx.lineTo(x + arm, y + arm);
    ctx.moveTo(x + arm, y - arm);
    ctx.lineTo(x - arm, y + arm);
    ctx.stroke();
  }
}

/**
 * The court at a tick: the floor and its marks (when the map's court is known), recent deaths, the loose ball, then
 * everyone alive, the picked player last (on top).
 */
export function drawCourt(ctx: CanvasRenderingContext2D, width: number, height: number, replay: Replay, tick: number, colors: HudColors, options: CourtOptions,
  court: ReplayCourt | null = null): void {
  const view = fitCourt(replay, width, height);
  ctx.clearRect(0, 0, width, height);
  drawFloor(ctx, view, replay, colors);
  if (court) drawMarks(ctx, view, court, colors);
  drawDeaths(ctx, view, replay, tick, colors);

  const ball = looseBallAt(replay, tick);
  if (ball) {
    const [x, y] = toCanvas(view, ball.x, ball.y);
    ctx.fillStyle = colors.gold;
    ctx.strokeStyle = colors.surface;
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    ctx.arc(x, y, Math.max(4, markerRadius(view) * 0.55), 0, 2 * Math.PI);
    ctx.fill();
    ctx.stroke();
  }

  const moments = momentsAt(replay, tick).sort((a, b) => Number(a.player.id === options.selected) - Number(b.player.id === options.selected));
  if (options.trails) {
    for (const moment of moments)
      drawTrail(ctx, view, replay, tick, moment, teamColor(colors, moment.player.team));
  }
  for (const moment of moments)
    drawPlayer(ctx, view, moment, colors, options);
}
