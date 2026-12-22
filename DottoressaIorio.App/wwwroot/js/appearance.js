// Apply preferences before first paint, even when the Blazor circuit is starting.
window.praxiom = (() => {
    const root = document.documentElement;
    const dark = matchMedia('(prefers-color-scheme: dark)');
    const mobile = matchMedia('(max-width: 750px)');
    const read = key => {
        try { return localStorage.getItem('praxiom.v2.' + key); }
        catch { return null; }
    };
    const save = (key, value) => {
        try { localStorage.setItem('praxiom.v2.' + key, value); }
        catch { /* Storage is optional. Keep the in-memory choice. */ }
    };

    let theme = read('theme');
    if (!['dark', 'light'].includes(theme)) theme = 'system';
    let collapsed = read('collapsed') === 'true';

    function syncTheme() {
        root.dataset.theme = theme === 'system' ? (dark.matches ? 'dark' : 'light') : theme;
        root.dataset.preference = theme;
        const select = document.getElementById('theme-select');
        if (select) select.value = theme;
        document.querySelectorAll('input[name="appearance"]').forEach(input => {
            input.checked = input.value === theme;
        });
    }

    syncTheme();
    dark.addEventListener('change', syncTheme);
    document.addEventListener('change', event => {
        if (!event.target.matches('#theme-select, input[name="appearance"]')) return;
        theme = event.target.value;
        save('theme', theme);
        syncTheme();
    });

    function syncMenu(open = false) {
        root.classList.toggle('compact', collapsed);
        const menu = document.getElementById('menu');
        if (!menu) return;
        root.classList.toggle('drawer-open', open);
        document.getElementById('sidebarMenu').inert = mobile.matches && !open;
        document.querySelector('.workspace').inert = open;
        document.querySelector('.skip-link').inert = open;
        menu.setAttribute('aria-expanded', open);
        const toggle = document.getElementById('collapse');
        toggle.title = collapsed ? 'Espandi menu' : 'Riduci menu';
        toggle.setAttribute('aria-label', toggle.title);
        toggle.setAttribute('aria-expanded', !collapsed);
    }

    function closeDrawer() {
        if (!root.classList.contains('drawer-open')) return;
        syncMenu();
        document.getElementById('menu').focus();
    }

    syncMenu();
    mobile.addEventListener('change', () => syncMenu());
    document.addEventListener('click', event => {
        if (event.target.closest('#drawer-close, .drawer-backdrop')) closeDrawer();
        if (!event.target.closest('#menu, #collapse')) return;
        if (mobile.matches) {
            syncMenu(true);
            const nav = document.getElementById('sidebarMenu');
            (nav.querySelector('.active, .current-section a') || nav.querySelector('a')).focus();
        } else {
            collapsed = !collapsed;
            save('collapsed', collapsed);
            syncMenu();
        }
    });
    document.addEventListener('keydown', event => {
        if (!root.classList.contains('drawer-open')) return;
        if (event.key === 'Escape') {
            event.preventDefault();
            closeDrawer();
        }
        if (event.key !== 'Tab') return;
        const first = document.getElementById('drawer-close');
        const last = document.getElementById('theme-select');
        if (document.activeElement === (event.shiftKey ? first : last)) {
            event.preventDefault();
            (event.shiftKey ? last : first).focus();
        }
    });

    return {
        syncTheme,
        initMenu() { syncMenu(); syncTheme(); },
        closeDrawer,
        focusTemplate() { document.getElementById('TemplateId')?.focus(); },
        showConflict(dialog) {
            dialog.addEventListener('cancel', event => {
                event.preventDefault();
                dialog.querySelector('[data-cancel]').click();
            });
            dialog.showModal();
        }
    };
})();
