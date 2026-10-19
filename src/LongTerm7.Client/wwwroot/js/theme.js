// 화면 테마 (system | light | dark). 첫 화면이 그려지기 전에 적용하려고 index.html <head>에서 바로 불러온다.
// 고른 값은 이 기기에만 저장한다. BrowserInterop.cs가 window.lt7Theme으로 부른다.
(() => {
  const KEY = 'lt7.theme';
  const MODES = ['system', 'light', 'dark'];
  const systemDark = window.matchMedia('(prefers-color-scheme: dark)');

  const read = () => {
    try {
      const mode = localStorage.getItem(KEY);
      return MODES.includes(mode) ? mode : 'system';
    } catch {
      return 'system'; // 저장소가 막힌 브라우저
    }
  };

  const apply = (mode) => {
    const root = document.documentElement;
    if (mode === 'system') root.removeAttribute('data-theme');
    else root.setAttribute('data-theme', mode);
    const dark = mode === 'dark' || (mode === 'system' && systemDark.matches);
    // 모바일 브라우저 주소창 색을 --surface에 맞춘다 (app.css)
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', dark ? '#161d2f' : '#ffffff');
  };

  window.lt7Theme = {
    get: read,
    set(mode) {
      if (!MODES.includes(mode)) mode = 'system';
      try {
        if (mode === 'system') localStorage.removeItem(KEY);
        else localStorage.setItem(KEY, mode);
      } catch { /* 저장하지 못하면 이번 화면에만 적용한다 */ }
      apply(mode);
      return mode;
    },
  };

  apply(read());
  systemDark.addEventListener('change', () => apply(read()));
})();
