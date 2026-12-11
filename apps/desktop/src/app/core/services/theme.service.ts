import { Injectable, OnDestroy, signal } from '@angular/core';
import { updatePrimaryPalette, updateSurfacePalette } from '@primeuix/themes';

export type ThemePreference = 'system' | 'light' | 'dark';
export type ResolvedTheme = 'light' | 'dark';
export type VisualTheme = 'violet' | 'ocean' | 'graphite';

const modeStorageKey = 'sap-b1-companion.theme';
const paletteStorageKey = 'sap-b1-companion.palette';

const palettes = {
  violet: {
    primary: {
      50: '#f6f0ff',
      100: '#e9dcff',
      200: '#d8c3ff',
      300: '#c3a1ff',
      400: '#a577ed',
      500: '#7045d3',
      600: '#6539c3',
      700: '#5329a6',
      800: '#432282',
      900: '#351b66',
      950: '#210d43',
    },
    surface: {
      0: '#ffffff',
      50: '#fafafb',
      100: '#f3f3f4',
      200: '#e5e5e9',
      300: '#d0d0d9',
      400: '#a5a5b0',
      500: '#858593',
      600: '#686876',
      700: '#504d5b',
      800: '#37323f',
      900: '#211f29',
      950: '#16151b',
    },
  },
  ocean: {
    primary: {
      50: '#eafafa',
      100: '#d3f4f3',
      200: '#a9e7e6',
      300: '#78d4d4',
      400: '#42bbbb',
      500: '#0c7f86',
      600: '#0a6c73',
      700: '#07565d',
      800: '#08454c',
      900: '#083840',
      950: '#06272d',
    },
    surface: {
      0: '#ffffff',
      50: '#f5f9fa',
      100: '#eaf3f5',
      200: '#dce8eb',
      300: '#bfd1d5',
      400: '#94afb6',
      500: '#6f8e97',
      600: '#587078',
      700: '#3e5962',
      800: '#29454c',
      900: '#172b31',
      950: '#0d1b20',
    },
  },
  graphite: {
    primary: {
      50: '#edf5ff',
      100: '#dcecff',
      200: '#bfdbff',
      300: '#99c4ff',
      400: '#72a8f3',
      500: '#275fb7',
      600: '#22549f',
      700: '#1b437f',
      800: '#183765',
      900: '#172f54',
      950: '#0e1d36',
    },
    surface: {
      0: '#ffffff',
      50: '#f6f8fb',
      100: '#eef2f6',
      200: '#dae1e9',
      300: '#bdc9d5',
      400: '#98a8ba',
      500: '#7a8b99',
      600: '#5b6d7e',
      700: '#42586b',
      800: '#32485c',
      900: '#1b2938',
      950: '#111a25',
    },
  },
} as const;

@Injectable({ providedIn: 'root' })
export class ThemeService implements OnDestroy {
  private readonly systemTheme =
    typeof window.matchMedia === 'function'
      ? window.matchMedia('(prefers-color-scheme: dark)')
      : null;
  readonly preference = signal<ThemePreference>(this.savedPreference());
  readonly resolved = signal<ResolvedTheme>('light');
  readonly palette = signal<VisualTheme>(this.savedPalette());

  private readonly onSystemThemeChange = () => this.applyTheme();

  constructor() {
    this.systemTheme?.addEventListener('change', this.onSystemThemeChange);
    this.applyPalette();
    this.applyTheme();
  }

  ngOnDestroy(): void {
    this.systemTheme?.removeEventListener('change', this.onSystemThemeChange);
  }

  setPreference(preference: ThemePreference): void {
    this.preference.set(preference);
    try {
      window.localStorage.setItem(modeStorageKey, preference);
    } catch {
      // The selection still applies for this window when storage is unavailable.
    }
    this.applyTheme();
  }

  setPalette(palette: VisualTheme): void {
    this.palette.set(palette);
    try {
      window.localStorage.setItem(paletteStorageKey, palette);
    } catch {
      // The selection still applies for this window when storage is unavailable.
    }
    this.applyPalette();
  }

  refreshPalette(): void {
    this.applyPalette();
  }

  private savedPreference(): ThemePreference {
    try {
      const saved = window.localStorage.getItem(modeStorageKey);
      if (saved === 'system' || saved === 'light' || saved === 'dark') return saved;
    } catch {
      // Use the operating-system setting when storage is unavailable.
    }
    return 'system';
  }

  private savedPalette(): VisualTheme {
    try {
      const saved = window.localStorage.getItem(paletteStorageKey);
      if (saved === 'violet' || saved === 'ocean' || saved === 'graphite') return saved;
    } catch {
      // Keep the default palette when storage is unavailable.
    }
    return 'violet';
  }

  private applyPalette(): void {
    const palette = this.palette();
    document.documentElement.dataset['palette'] = palette;
    updatePrimaryPalette(palettes[palette].primary);
    updateSurfacePalette(palettes[palette].surface);
  }

  private applyTheme(): void {
    const preference = this.preference();
    const resolved =
      preference === 'system' ? (this.systemTheme?.matches ? 'dark' : 'light') : preference;
    this.resolved.set(resolved);
    document.documentElement.dataset['theme'] = resolved;
    document.documentElement.classList.toggle('app-dark', resolved === 'dark');
  }
}
