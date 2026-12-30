/**
 * A recorded clip's picture: the 3D view with what lies over it on the page, which the view's own canvas has not: the score and the clock at the top, the
 * kills beside them, and the medals of the player the camera is with. Drawn as they are in full screen (replayScore, replayFeed and replayMedals), in
 * proportion to the picture.
 */
import { HudColors } from '@shared/charts/hudColors';
import { teamColor } from './replayCourt';
import { FeedLine } from './replayEvents';
import type { MedalPictures, ShownMedal } from './replayMedalFeed';
import type { ReplayPlayer } from './replayFile';

/** What there is to tell at a moment. */
export interface ClipHud {
  sides: readonly { team: number, name: string, score: number, players: readonly { alive: boolean }[] }[],
  clock: string,
  feed: readonly FeedLine[],
  medals: readonly ShownMedal[],
}

const GLASS = 'rgba(6, 9, 14, 0.66)';
const SHADOW = 'rgba(0, 0, 0, 0.8)';
/** The light along a medal's name, the game's own color (replayMedals.component.scss). */
const SHINE = '#275964';
/** The medal feed's place on the game's screen of 3840 by 2160: its lines end so far left of the middle, and the first is so far down. */
const FEED = { left: 520, down: 1038, icon: 105, gap: 30, name: 36 } as const;

type Context = CanvasRenderingContext2D;

/** Writes a line of parts, each in its color, one after another; gives how wide it is. */
function written(ctx: Context, parts: readonly { text: string, color: string }[], x: number, y: number): number {
  let at = x;
  for (const { text, color } of parts) {
    ctx.fillStyle = color;
    ctx.fillText(text, at, y);
    at += ctx.measureText(text).width;
  }
  return at - x;
}

function drawScore(ctx: Context, width: number, unit: number, { sides, clock }: ClipHud, colors: HudColors): void {
  const [tall, top, middle] = [52 * unit, 16 * unit, width / 2];
  ctx.textBaseline = 'middle';
  ctx.textAlign = 'center';
  ctx.font = `600 ${24 * unit}px ${colors.mono}`;
  const half = ctx.measureText('00:00').width / 2 + 18 * unit;
  ctx.fillStyle = GLASS;
  ctx.fillRect(middle - half, top, half * 2, tall);
  ctx.fillStyle = colors.heading;
  ctx.fillText(clock, middle, top + tall / 2);
  for (const { team, name, score, players } of sides) {
    const way = team === 0 ? -1 : 1, from = middle + way * (half + 4 * unit), color = teamColor(colors, team);
    ctx.textAlign = way < 0 ? 'right' : 'left';
    ctx.font = `700 ${40 * unit}px ${colors.font}`;
    const number = ctx.measureText(String(score)).width;
    ctx.font = `600 ${18 * unit}px ${colors.font}`;
    const long = 22 * unit + number + 16 * unit + ctx.measureText(name.toUpperCase()).width + 26 * unit;
    const glass = ctx.createLinearGradient(from, 0, from + way * long, 0);
    glass.addColorStop(0, GLASS);
    glass.addColorStop(0.55, GLASS);
    glass.addColorStop(1, 'rgba(6, 9, 14, 0)');
    ctx.fillStyle = glass;
    ctx.fillRect(Math.min(from, from + way * long), top, long, tall);
    ctx.fillStyle = color;
    ctx.fillRect(Math.min(from, from + way * long), top + tall, long, 3 * unit);
    ctx.fillStyle = colors.text;
    ctx.fillText(name.toUpperCase(), from + way * (22 * unit + number + 16 * unit), top + tall * 0.44);
    ctx.fillStyle = colors.heading;
    ctx.font = `700 ${40 * unit}px ${colors.font}`;
    ctx.fillText(String(score), from + way * 22 * unit, top + tall * 0.44);
    players.forEach(({ alive }, i) => {
      ctx.fillStyle = alive ? color : 'rgba(255, 255, 255, 0.28)';
      const x = from + way * (22 + i * 18) * unit;
      ctx.fillRect(way < 0 ? x - 14 * unit : x, top + tall - 8 * unit, 14 * unit, 4 * unit);
    });
  }
}

function drawFeed(ctx: Context, width: number, unit: number, feed: readonly FeedLine[], colors: HudColors): void {
  ctx.font = `500 ${18 * unit}px ${colors.font}`;
  ctx.textAlign = 'left';
  ctx.textBaseline = 'middle';
  const player = (who: ReplayPlayer | null) => ({ text: who?.name ?? 'A player', color: [colors.blueText, colors.redText][who?.team ?? 2] ?? colors.text });
  feed.forEach(({ killer, victim, weapon }, i) => {
    const parts = [...(killer ? [player(killer), { text: ' killed ', color: colors.muted }] : []), player(victim),
      ...(killer ? [] : [{ text: ' died', color: colors.muted }]), ...(weapon ? [{ text: ` · ${weapon}`, color: colors.muted }] : [])];
    const long = parts.reduce((sum, { text }) => sum + ctx.measureText(text).width, 0), [tall, pad] = [30 * unit, 12 * unit];
    const [x, y] = [width - 24 * unit - long - pad * 2, (16 + i * 34) * unit];
    ctx.fillStyle = GLASS;
    ctx.fillRect(x, y, long + pad * 2, tall);
    written(ctx, parts, x + pad, y + tall / 2);
  });
}

function drawMedals(ctx: Context, width: number, height: number, medals: readonly ShownMedal[], pictures: MedalPictures, image: CanvasImageSource, colors: HudColors): void {
  const u = height / 2160, side = pictures.sheet.size, right = width / 2 - FEED.left * u, icon = FEED.icon * u;
  ctx.textAlign = 'right';
  ctx.textBaseline = 'middle';
  for (const { name, column, row, pose } of medals) {
    const y = (FEED.down + pose.down) * u;
    const size = icon * pose.icon.scale;
    ctx.globalAlpha = pose.icon.opacity;
    ctx.drawImage(image, column * side, row * side, side, side, right - icon / 2 - size / 2, y + pose.drop * u - size / 2, size, size);
    ctx.globalAlpha = pose.name.opacity;
    ctx.font = `600 ${FEED.name * u}px ${colors.font}`;
    const text = name.toUpperCase(), long = ctx.measureText(text).width, end = right - icon - FEED.gap * u, tall = 50 * u;
    ctx.save();
    ctx.translate(end - long / 2, y);
    ctx.scale(pose.name.scale, pose.name.scale);
    ctx.shadowColor = '#000';
    ctx.shadowBlur = 4 * u;
    ctx.shadowOffsetX = ctx.shadowOffsetY = 3 * u;
    ctx.fillStyle = '#fff';
    ctx.textAlign = 'center';
    ctx.fillText(text, 0, 0);
    ctx.restore();
    ctx.save();
    ctx.globalCompositeOperation = 'lighter';
    ctx.globalAlpha = pose.name.opacity * pose.shine.opacity;
    ctx.fillStyle = SHINE;
    const wide = long * pose.shine.width;
    ctx.fillRect(pose.shine.from === 0 ? end - long : end - wide, y - tall / 2, wide, tall);
    ctx.restore();
  }
  ctx.globalAlpha = 1;
}

/** Draws what lies over the picture onto one of this size. */
export function drawClipHud(ctx: Context, width: number, height: number, hud: ClipHud, colors: HudColors, medals: { pictures: MedalPictures, image: CanvasImageSource } | null): void {
  ctx.save();
  // Sized for a picture 1080 high, and no smaller than one can read
  const unit = Math.max(height / 1080, 0.55);
  ctx.shadowColor = SHADOW;
  ctx.shadowBlur = 3 * unit;
  drawScore(ctx, width, unit, hud, colors);
  drawFeed(ctx, width, unit, hud.feed, colors);
  ctx.shadowColor = 'transparent';
  if (medals && hud.medals.length > 0) drawMedals(ctx, width, height, hud.medals, medals.pictures, medals.image, colors);
  ctx.restore();
}
