// Watches a page's WebGL from outside the app: which shaders failed to build, which calls WebGL refused, and which
// programs draw what, with the values of their uniforms (courtShaders.spec.ts).
import type { Page } from '@playwright/test';

/** A program the page has drawn with. */
export interface GlProgram {
  /** Those of the uniforms asked for that it has, by name (an array by its first entry, `lights[0]` as `lights`): each one's value, numbers alone. */
  uniforms: Record<string, number[]>;
  /** How many indices (or vertices) its draws had, each number once. */
  counts: number[];
}

/** A program's texture samplers, by the shader that reads them (one read by both is in both), an array's each by itself. */
export interface GlSamplers {
  /** The material the program was made for. */
  material: string;
  vertex: string[];
  fragment: string[];
}
/** What the page's programs read, and what is wrong with it. */
export interface GlTextures {
  /** Every program that linked, those the app let go of since too; each material's different programs once. */
  programs: GlSamplers[];
  /** Samplers left on a texture unit another of the program's has, or one there is none of; and shaders whose samplers could not be told. */
  faults: string[];
}

/**
 * The least WebGL 2 promises, and all it gives on Windows (Direct3D 11) and on Macs: a runner's software renderer gives
 * more, so the page is told these (MAX_TEXTURE_IMAGE_UNITS and its like), and three.js does as it does there.
 */
export const TEXTURE_LIMITS = { fragment: 16, vertex: 16, both: 32 } as const;

/** What the page's WebGL has done so far. */
export interface GlRecord {
  /** Every shader that did not compile and every program that did not link, with the driver's own words. */
  broken: string[];
  /** Every error WebGL reported, with the draw it was found at. */
  errors: string[];
  programs: GlProgram[];
}

interface Recorder { read(names: readonly string[]): GlRecord, forgetDraws(): void, textures(): GlTextures }
type Recorded = typeof globalThis & { glRecorder: Recorder };

/** Starts the watch: before the page is opened. */
export async function recordGl(page: Page): Promise<void> {
  await page.addInitScript(limits => {
    const linked = new Map<string, { material: string, vertex: string, fragment: string }>();
    const broken: string[] = [], errors = new Set<string>();
    const named = new WeakMap<WebGLProgram, string>();
    const drawn = new Map<WebGLProgram, Set<number>>();
    const contexts = new Map<WebGLProgram, WebGL2RenderingContext>();
    const current = new WeakMap<WebGL2RenderingContext, WebGLProgram | null>();
    const gl = WebGL2RenderingContext.prototype;
    const { getExtension, getParameter, linkProgram, useProgram, drawElements, drawArrays, drawElementsInstanced, drawArraysInstanced } = gl;

    gl.getParameter = function (name) {
      if (name === this.MAX_TEXTURE_IMAGE_UNITS) return limits.fragment;
      if (name === this.MAX_VERTEX_TEXTURE_IMAGE_UNITS) return limits.vertex;
      return (name === this.MAX_COMBINED_TEXTURE_IMAGE_UNITS ? limits.both : getParameter.call(this, name)) as unknown;
    };
    const samplersOf = (context: WebGL2RenderingContext, program: WebGLProgram): string[] => {
      const kinds: number[] = [context.SAMPLER_2D, context.SAMPLER_3D, context.SAMPLER_CUBE, context.SAMPLER_2D_ARRAY, context.SAMPLER_2D_SHADOW, context.SAMPLER_CUBE_SHADOW, context.SAMPLER_2D_ARRAY_SHADOW,
        context.INT_SAMPLER_2D, context.INT_SAMPLER_3D, context.INT_SAMPLER_CUBE, context.INT_SAMPLER_2D_ARRAY,
        context.UNSIGNED_INT_SAMPLER_2D, context.UNSIGNED_INT_SAMPLER_3D, context.UNSIGNED_INT_SAMPLER_CUBE, context.UNSIGNED_INT_SAMPLER_2D_ARRAY];
      return Array.from({ length: Number(context.getProgramParameter(program, context.ACTIVE_UNIFORMS)) }, (_, i) => context.getActiveUniform(program, i)!)
        .filter(uniform => kinds.includes(uniform.type)).flatMap(({ name, size }) => size === 1 ? [name] : Array.from({ length: size }, (_, i) => name.replace(/\[0\]$/, `[${i}]`)));
    };
    /** Sources, compiled and linked as they are: the samplers the compiler finds in use, or its words when it takes them not. */
    const readBy = (context: WebGL2RenderingContext, vertex: string, fragment: string): { used: string[], refused: string | null } => {
      const program = context.createProgram();
      for (const [kind, source] of [[context.VERTEX_SHADER, vertex], [context.FRAGMENT_SHADER, fragment]] as const) {
        const shader = context.createShader(kind)!;
        context.shaderSource(shader, source);
        context.compileShader(shader);
        context.attachShader(program, shader);
      }
      linkProgram.call(context, program);
      const linkedNow = Boolean(context.getProgramParameter(program, context.LINK_STATUS));
      const used = linkedNow ? samplersOf(context, program) : [];
      const said = (context.getAttachedShaders(program) ?? []).map(shader => context.getShaderInfoLog(shader)).join('\n');
      const refused = linkedNow ? null : `${context.getProgramInfoLog(program)}\n${said}`;
      context.deleteProgram(program);
      return { used, refused };
    };
    /**
     * What each shader of a program reads. WebGL says which uniforms a program uses, not which of its two shaders does,
     * so each is linked with an empty other, in a context of its own: the vertex shader as it is, the fragment shader
     * with its varyings (three.js's `#define varying in`) made plain variables, which no vertex shader has to give.
     */
    const byShader = (): { programs: GlSamplers[], refused: string[] } => {
      const context = new OffscreenCanvas(1, 1).getContext('webgl2')!;
      // A batch's shaders ask for it by name
      context.getExtension('WEBGL_multi_draw');
      const refused: string[] = [];
      const programs = [...linked.values()].map(({ material, vertex, fragment }) => {
        const above = readBy(context, vertex, '#version 300 es\nprecision mediump float;\nout vec4 color;\nvoid main() { color = vec4(0.0); }');
        const below = readBy(context, '#version 300 es\nvoid main() { gl_Position = vec4(0.0); }', fragment.replace(/#define varying in\b/, '#define varying').replace(/\bflat varying\b/g, 'varying'));
        for (const { refused: words } of [above, below]) if (words) refused.push(`${material}: its samplers could not be told: ${words}`);
        return { material, vertex: above.used, fragment: below.used };
      });
      context.getExtension('WEBGL_lose_context')?.loseContext();
      return { programs, refused };
    };
    /** The drawn programs' samplers that share a unit with another of the program's, or stand on one past the last. */
    const wrongUnits = (): string[] => [...drawn].flatMap(([program]) => {
      const context = contexts.get(program)!;
      if (!context.isProgram(program)) return [];
      const on = new Map<number, string>();
      return samplersOf(context, program).flatMap(name => {
        const unit = Number(context.getUniform(program, context.getUniformLocation(program, name)!)), other = on.get(unit);
        on.set(unit, name);
        const material = materialOf(program);
        if (unit >= limits.both) return [`${material}: ${name} is on texture unit ${unit}, past the last`];
        return other === undefined ? [] : [`${material}: ${name} and ${other} are both on texture unit ${unit}`];
      });
    });
    /** The source of one of a program's two shaders. */
    const sourceOf = (context: WebGL2RenderingContext, program: WebGLProgram, kind: number): string => {
      const shader = (context.getAttachedShaders(program) ?? []).find(attached => context.getShaderParameter(attached, context.SHADER_TYPE) === kind);
      return shader ? context.getShaderSource(shader) ?? '' : '';
    };
    /** The material three.js made a shader for, by the lines it writes at the top of it. */
    const nameIn = (source: string): string => ['SHADER_NAME', 'SHADER_TYPE']
      .map(line => new RegExp(`#define ${line} (\\S.*)`).exec(source)?.[1]).filter(Boolean).join(', a ') || 'an unnamed material';
    const materialOf = (program: WebGLProgram): string => named.get(program) ?? 'an unnamed material';

    gl.linkProgram = function (program) {
      linkProgram.call(this, program);
      if (this.getProgramParameter(program, this.LINK_STATUS)) {
        // Kept now: three.js deletes both shaders once they are linked
        const vertex = sourceOf(this, program, this.VERTEX_SHADER), fragment = sourceOf(this, program, this.FRAGMENT_SHADER), material = nameIn(vertex);
        named.set(program, material);
        linked.set(vertex + fragment, { material, vertex, fragment });
        return;
      }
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

    // Many pieces in one call (a batch): each counts as a draw of its own
    const wrapped = new WeakSet<object>();
    gl.getExtension = function (this: WebGL2RenderingContext, name: string) {
      const found = (getExtension as (this: WebGL2RenderingContext, name: string) => WEBGL_multi_draw | null).call(this, name);
      if (name !== 'WEBGL_multi_draw' || !found || wrapped.has(found)) return found;
      wrapped.add(found);
      const multi = found.multiDrawElementsWEBGL.bind(found);
      found.multiDrawElementsWEBGL = (mode, counts, countsFrom, type, offsets, offsetsFrom, pieces) => {
        multi(mode, counts, countsFrom, type, offsets, offsetsFrom, pieces);
        for (let piece = 0; piece < pieces; piece++) after(this, (counts as Int32Array)[countsFrom + piece]);
      };
      return found;
    } as typeof gl.getExtension;

    // Looked up once a program: asked anew at every reading, a slow runner did little else
    const places = new WeakMap<WebGLProgram, Map<string, WebGLUniformLocation>>();
    const placesOf = (context: WebGL2RenderingContext, program: WebGLProgram): Map<string, WebGLUniformLocation> => {
      const known = places.get(program);
      if (known) return known;
      const found = new Map<string, WebGLUniformLocation>();
      const count = Number(context.getProgramParameter(program, context.ACTIVE_UNIFORMS));
      for (let i = 0; i < count; i++) {
        const { name } = context.getActiveUniform(program, i)!;
        const place = context.getUniformLocation(program, name);
        // One of a uniform block has no place of its own
        if (place) found.set(name.replace(/\[0\]$/, ''), place);
      }
      places.set(program, found);
      return found;
    };
    const uniformsOf = (context: WebGL2RenderingContext, program: WebGLProgram, names: readonly string[]): Record<string, number[]> => {
      const found = placesOf(context, program);
      return Object.fromEntries(names.filter(name => found.has(name)).map(name => {
        const value = context.getUniform(program, found.get(name)!) as number | boolean | ArrayLike<number>;
        return [name, typeof value === 'object' ? Array.from(value, Number) : [Number(value)]];
      }));
    };
    (globalThis as Recorded).glRecorder = {
      read: names => ({
        broken, errors: [...errors],
        // One the app let go of (a shader patched since) is no program anymore
        programs: [...drawn].flatMap(([program, counts]) => {
          const context = contexts.get(program)!;
          return counts.size > 0 && context.isProgram(program) ? [{ uniforms: uniformsOf(context, program, names), counts: [...counts] }] : [];
        }),
      }),
      textures: () => {
        const { programs, refused } = byShader();
        return { programs, faults: [...refused, ...wrongUnits()] };
      },
      forgetDraws: () => { for (const counts of drawn.values()) counts.clear(); },
    };
  }, TEXTURE_LIMITS);
}

/** What the page's WebGL has done so far (since forgetGlDraws, of the draws), with the programs' uniforms of these names. */
export const readGl = (page: Page, names: readonly string[]): Promise<GlRecord> => page.evaluate(asked => (globalThis as Recorded).glRecorder.read(asked), names);
/** Forgets which draws were made, to tell what is drawn from now on. */
export const forgetGlDraws = (page: Page): Promise<void> => page.evaluate(() => (globalThis as Recorded).glRecorder.forgetDraws());
/** Which textures each material's shaders read: asked once all is drawn, since it builds every shader again. */
export const readTextures = (page: Page): Promise<GlTextures> => page.evaluate(() => (globalThis as Recorded).glRecorder.textures());
