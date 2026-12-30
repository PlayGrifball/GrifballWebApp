import { inject, Injectable } from '@angular/core';
import { HudColors, readHudColors } from '@shared/charts/hudColors';
import { drawClipHud } from './replayClipPicture';
import type { ClipStage } from './replayClips';
import { MedalPictures, ReplayMedalFeed } from './replayMedalFeed';
import { ReplayPlayback } from './replayPlayback';

/** The canvas a clip is recorded from when it has the score, the kills and the medals in it: a copy of the 3D view's, picture by picture, with those drawn on it. One per viewer. */
@Injectable()
export class ReplayClipCanvas {
  private readonly playback = inject(ReplayPlayback);
  private readonly medals = inject(ReplayMedalFeed);
  private stage: ClipStage | null = null;
  private image: { pictures: MedalPictures, image: HTMLImageElement } | null = null;

  /** Copies the stage's pictures from now on; gives the canvas they are on, or the stage's own where there can be no other. */
  begin(stage: ClipStage): HTMLCanvasElement {
    this.end();
    const canvas = stage.canvas.ownerDocument.createElement('canvas'), ctx = canvas.getContext('2d', { alpha: false });
    if (!ctx) return stage.canvas;
    // One size for the whole clip: a video has no other
    [canvas.width, canvas.height] = [stage.canvas.width, stage.canvas.height];
    const colors = readHudColors(stage.canvas);
    this.stage = stage;
    stage.scene.onDrawn(() => this.copy(ctx, stage.canvas, colors));
    return canvas;
  }

  end(): void {
    this.stage?.scene.onDrawn(null);
    this.stage = null;
  }

  private copy(ctx: CanvasRenderingContext2D, from: HTMLCanvasElement, colors: HudColors): void {
    const { width, height } = ctx.canvas;
    ctx.drawImage(from, 0, 0, width, height);
    const pictures = this.pictures();
    drawClipHud(ctx, width, height, { sides: this.playback.sides(), clock: this.playback.clock(), feed: this.playback.feed(), medals: this.medals.shown() }, colors, pictures);
  }

  /** The medals' pictures once they can be drawn. */
  private pictures(): { pictures: MedalPictures, image: HTMLImageElement } | null {
    const pictures = this.medals.pictures();
    if (!pictures) return null;
    if (this.image?.pictures !== pictures) {
      const image = new Image();
      image.src = pictures.url;
      this.image = { pictures, image };
    }
    return this.image.image.complete && this.image.image.naturalWidth > 0 ? this.image : null;
  }
}
