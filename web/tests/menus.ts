// Helpers of the specs of the right-click menu shell (web/lib/menu-shell.mjs): a menu is opened from the page with items that write what they did into window.__did.
import type { Page } from '@playwright/test';

export type Spec = string | { label?: string; head?: string; children?: Spec[]; disabled?: boolean; reason?: string; checked?: boolean; hint?: string; title?: string; edits?: boolean; colour?: { now: string | null; own: boolean } };

/** Opens a menu at a place with the items; a row that is chosen writes its label into window.__did (a colour that is set writes `colour:<value>`). */
export async function openMenu(page: Page, items: Spec[], options: { plan?: string; at?: [number, number]; readOnly?: boolean; focus?: string } = {}) {
  await page.evaluate(async ({ items, options }) => {
    const w = window as any;
    w.__did = [];
    const make = (spec: any): any => {
      if (spec === '-') return '-';
      if (typeof spec === 'string') return { label: spec, fn: () => w.__did.push(spec) };
      if (spec.head) return { head: spec.head };
      if (spec.colour) return { colour: { now: spec.colour.now, own: spec.colour.own, set: (value: string | null) => w.__did.push(`colour:${value}`) } };
      const { children, ...rest } = spec;
      return { ...rest, fn: () => w.__did.push(spec.label), ...(children ? { children: children.map(make) } : {}) };
    };
    const { showMenu } = await import('/app/ui.js');
    if (options.focus) (document.querySelector(options.focus) as HTMLElement)?.focus();
    showMenu(options.at?.[0] ?? 200, options.at?.[1] ?? 120, items.map(make), { plan: options.plan, readOnly: options.readOnly });
  }, { items, options });
}

export const did = (page: Page) => page.evaluate(() => (window as any).__did as string[]);

/** Nine names: enough for the field to search in. */
export const NINE: Spec[] = ['Alpha one', 'Bravo two', 'Charlie three', 'Delta four', 'Echo five', 'Foxtrot six', 'Golf seven', 'Hotel eight', 'India nine'];
