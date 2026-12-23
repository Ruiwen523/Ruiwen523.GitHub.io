// Track the selected chapter while diagrams, fonts and practice decks change the layout.
(() => {
  function followChapter() {
    if (!location.hash) return;

    const controller = new AbortController();
    const { signal } = controller;
    const align = () => {
      if (signal.aborted) return;
      const heading = document.querySelector('article .content :is(h2, h3, h4):target');
      heading?.scrollIntoView({ block: 'start', behavior: 'instant' });
    };

    // A resize can happen before or after the browser's own fragment navigation.
    const observer = new ResizeObserver(align);
    observer.observe(document.querySelector('article'));
    window.addEventListener('load', () => requestAnimationFrame(align), { once: true, signal });

    // Never pull the reader back after they start interacting with the page.
    const stop = () => {
      observer.disconnect();
      controller.abort();
    };
    for (const event of ['wheel', 'touchstart', 'pointerdown', 'keydown', 'hashchange', 'pagehide']) {
      window.addEventListener(event, stop, { passive: true, signal });
    }
  }

  // A reader may follow another chapter link before the exercises finish loading.
  window.addEventListener('hashchange', followChapter);
  if (performance.getEntriesByType('navigation')[0]?.type !== 'back_forward') followChapter();
})();
