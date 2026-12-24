// Watches a page's WebGL from outside the app: which shaders failed to build, which calls WebGL refused, and which
// programs draw what, with the values of their uniforms (courtShaders.spec.ts).
import type { Page } from '@playwright/test';

/** A program the page has drawn with. */
export interface GlProgram {
  /** Its uniforms by name (an array's by its first entry, `lights[0]` as `lights`): each one's value, numbers alone. */
  uniforms: Record<string, number[]>;
  /** How many indices (or vertices) its draws had, each number once. */
  counts: number[];
}

/** What the page's WebGL has done so far. */
export interface GlRecord {
  /** Every shader that did not compile and every program that did not link, with the driver's own words. */
  broken: string[];
  /** Every error WebGL reported, with the draw it was found at. */
  errors: string[];
  programs: GlProgram[];
}

interface Recorder { read(): GlRecord, forgetDraws(): void }
type Recorded = typeof globalThis & { glRecorder: Recorder };

/** Starts the watch: before the page is opened. */
export async function recordGl(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const broken: string[] = [], errors = new Set<string>();
    const drawn = new Map<WebGLProgram, Set<number>>();
    const contexts = new Map<WebGLProgram, WebGL2RenderingContext>();
    const current = new WeakMap<WebGL2RenderingContext, WebGLProgram | null>();
    const gl = WebGL2RenderingContext.prototype;
    const { linkProgram, useProgram, drawElements, drawArrays, drawElementsInstanced, drawArraysInstanced } = gl;

    gl.linkProgram = function (program) {
      linkProgram.call(this, program);
      if (this.getProgramParameter(program, this.LINK_STATUS)) return;
      const shaders = (this.getAttachedShaders(program) ?? []).filter(shader => !this.getShaderParameter(shader, this.COMPILE_STATUS));
      broken.push([this.getProgramInfoLog(program), ...shaders.map(shader => this.getShaderInfoLog(shader))].filter(Boolean).join('\n') || 'a program did not link, with no word why');
    };
    gl.useProgram = function (program) {
      current.set(this, program);
      useProgram.call(this, program);
    };
    /** What WebGL thinks of the calls made since it was last asked. */
    const check = (context: WebGL2RenderingContext, at: string) => {
      const names: Record<number, string> = { [context.INVALID_ENUM]: 'INVALID_ENUM', [context.INVALID_VALUE]: 'INVALID_VALUE', [context.INVALID_OPERATION]: 'INVALID_OPERATION',
        [context.INVALID_FRAMEBUFFER_OPERATION]: 'INVALID_FRAMEBUFFER_OPERATION', [context.OUT_OF_MEMORY]: 'OUT_OF_MEMORY', [context.CONTEXT_LOST_WEBGL]: 'CONTEXT_LOST_WEBGL' };
      for (let error = context.getError(); error !== context.NO_ERROR; error = context.getError()) {
        errors.add(`${names[error] ?? error} at ${at}`);
        if (error === context.CONTEXT_LOST_WEBGL) break;
      }
    };
    /** After a draw: that it was made, and whether WebGL took it. */
    const after = (context: WebGL2RenderingContext, count: number) => {
      const program = current.get(context);
      if (!program) return;
      contexts.set(program, context);
      const counts = drawn.get(program) ?? new Set();
      drawn.set(program, counts.add(count));
      check(context, `a draw of ${count}`);
    };
    // A picture's upload, told apart from the draw after it
    for (const name of ['texImage2D', 'texSubImage2D', 'texSubImage3D', 'generateMipmap'] as const) {
      const upload = gl[name] as (this: WebGL2RenderingContext, ...values: unknown[]) => void;
      Object.assign(gl, { [name](this: WebGL2RenderingContext, ...values: unknown[]) {
        check(this, `a call before ${name}`);
        upload.apply(this, values);
        check(this, name);
      } });
    }
    gl.drawElements = function (mode, count, type, offset) {
      drawElements.call(this, mode, count, type, offset);
      after(this, count);
    };
    gl.drawArrays = function (mode, first, count) {
      drawArrays.call(this, mode, first, count);
      after(this, count);
    };
    gl.drawElementsInstanced = function (mode, count, type, offset, instances) {
      drawElementsInstanced.call(this, mode, count, type, offset, instances);
      after(this, count);
    };
    gl.drawArraysInstanced = function (mode, first, count, instances) {
      drawArraysInstanced.call(this, mode, first, count, instances);
      after(this, count);
    };

    const uniformsOf = (context: WebGL2RenderingContext, program: WebGLProgram): Record<string, number[]> => {
      const uniforms: Record<string, number[]> = {};
      const count = Number(context.getProgramParameter(program, context.ACTIVE_UNIFORMS));
      for (let i = 0; i < count; i++) {
        const { name } = context.getActiveUniform(program, i)!;
        const place = context.getUniformLocation(program, name);
        // One of a uniform block has no place of its own
        if (!place) continue;
        const value = context.getUniform(program, place) as number | boolean | ArrayLike<number>;
        uniforms[name.replace(/\[0\]$/, '')] = typeof value === 'object' ? Array.from(value, Number) : [Number(value)];
      }
      return uniforms;
    };
    (globalThis as Recorded).glRecorder = {
      read: () => ({
        broken, errors: [...errors],
        // One the app let go of (a shader patched since) is no program anymore
        programs: [...drawn].flatMap(([program, counts]) => {
          const context = contexts.get(program)!;
          return counts.size > 0 && context.isProgram(program) ? [{ uniforms: uniformsOf(context, program), counts: [...counts] }] : [];
        }),
      }),
      forgetDraws: () => { for (const counts of drawn.values()) counts.clear(); },
    };
  });
}

/** What the page's WebGL has done so far (since forgetGlDraws, of the draws). */
export const readGl = (page: Page): Promise<GlRecord> => page.evaluate(() => (globalThis as Recorded).glRecorder.read());
/** Forgets which draws were made, to tell what is drawn from now on. */
export const forgetGlDraws = (page: Page): Promise<void> => page.evaluate(() => (globalThis as Recorded).glRecorder.forgetDraws());
