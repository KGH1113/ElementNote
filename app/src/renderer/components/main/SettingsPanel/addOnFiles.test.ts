import { describe, expect, it } from 'vitest';
import { cssLoadErrorKey, describeFilePath } from './addOnFiles';

describe('add-on file names', () => {
  it('names the file, then its folder with the home folder as ~', () => {
    expect(
      describeFilePath('/Users/kgh/games/adofai/adofai-configs/custom2.css'),
    ).toEqual({ name: 'custom2.css', folder: '~/games/adofai/adofai-configs' });
    expect(describeFilePath('/home/robin/Downloads/kps.js')).toEqual({
      name: 'kps.js',
      folder: '~/Downloads',
    });
    expect(describeFilePath('C:\\Users\\robin\\Desktop\\theme.css')).toEqual({
      name: 'theme.css',
      folder: '~\\Desktop',
    });
  });

  it('keeps folders outside home as they are', () => {
    expect(describeFilePath('/opt/styles/theme.css')).toEqual({
      name: 'theme.css',
      folder: '/opt/styles',
    });
    expect(describeFilePath('/theme.css')).toEqual({
      name: 'theme.css',
      folder: '/',
    });
    expect(describeFilePath('theme.css')).toEqual({
      name: 'theme.css',
      folder: '',
    });
    // A user whose name starts like another one's is not mistaken for home.
    expect(describeFilePath('/Users/kgh').folder).toBe('/Users');
  });

  it('says what to do for each reason a CSS file cannot be used', () => {
    expect(cssLoadErrorKey('NOT_FOUND')).toBe('settingsWorkspace.cssNotFound');
    expect(cssLoadErrorKey('TOO_LARGE')).toBe('settingsWorkspace.cssTooLarge');
    expect(cssLoadErrorKey('INVALID_UTF8')).toBe(
      'settingsWorkspace.cssUnreadable',
    );
    expect(cssLoadErrorKey(undefined)).toBe('settingsWorkspace.cssUnreadable');
  });
});
