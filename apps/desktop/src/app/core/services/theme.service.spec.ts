import { afterEach, describe, expect, it, vi } from 'vitest';
import { ThemeService } from './theme.service';

describe('ThemeService', () => {
  afterEach(() => {
    window.localStorage.removeItem('sap-b1-companion.theme');
    window.localStorage.removeItem('sap-b1-companion.palette');
    vi.unstubAllGlobals();
  });

  it('follows system changes and preserves an explicit choice', () => {
    window.localStorage.removeItem('sap-b1-companion.theme');
    let notifyChange: (() => void) | undefined;
    const media = {
      matches: false,
      addEventListener: vi.fn((_event: string, listener: () => void) => {
        notifyChange = listener;
      }),
      removeEventListener: vi.fn(),
    };
    vi.stubGlobal('matchMedia', () => media);

    const theme = new ThemeService();
    expect(theme.preference()).toBe('system');
    expect(theme.resolved()).toBe('light');

    media.matches = true;
    notifyChange?.();
    expect(theme.resolved()).toBe('dark');
    expect(document.documentElement.dataset['theme']).toBe('dark');

    theme.setPreference('light');
    expect(window.localStorage.getItem('sap-b1-companion.theme')).toBe('light');
    notifyChange?.();
    expect(theme.resolved()).toBe('light');
    theme.ngOnDestroy();
    expect(media.removeEventListener).toHaveBeenCalled();
  });

  it('restores a saved choice and ignores invalid stored values', () => {
    window.localStorage.setItem('sap-b1-companion.theme', 'dark');
    const saved = new ThemeService();
    expect(saved.preference()).toBe('dark');
    expect(saved.resolved()).toBe('dark');
    saved.ngOnDestroy();

    window.localStorage.setItem('sap-b1-companion.theme', 'invalid');
    const fallback = new ThemeService();
    expect(fallback.preference()).toBe('system');
    fallback.ngOnDestroy();
  });

  it('persists a complete visual palette independently of display mode', () => {
    window.localStorage.removeItem('sap-b1-companion.palette');
    const theme = new ThemeService();
    theme.setPreference('dark');
    theme.setPalette('ocean');
    expect(theme.palette()).toBe('ocean');
    expect(document.documentElement.dataset['palette']).toBe('ocean');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(window.localStorage.getItem('sap-b1-companion.palette')).toBe('ocean');
    theme.ngOnDestroy();

    const restored = new ThemeService();
    expect(restored.palette()).toBe('ocean');
    restored.setPalette('graphite');
    expect(document.documentElement.dataset['palette']).toBe('graphite');
    restored.ngOnDestroy();
  });
});
