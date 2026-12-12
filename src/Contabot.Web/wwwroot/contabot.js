// Contabot · pequeñas ayudas de navegador (tema y atajos). Sin dependencias.
window.contabot = (() => {
    const KEY = 'contabot-theme';
    let handler = null;

    const isDark = () => document.documentElement.dataset.theme !== 'light';

    function toggleTheme() {
        const next = isDark() ? 'light' : 'dark';
        document.documentElement.dataset.theme = next;
        const meta = document.querySelector('meta[name=theme-color]');
        if (meta) meta.content = next === 'light' ? '#F7F8F9' : '#0D1014'; // barra del navegador / app instalada
        try { localStorage.setItem(KEY, next); } catch { /* modo privado: se aplica solo a esta sesión */ }
        return next === 'dark';
    }

    // N = nuevo movimiento · Ctrl/Cmd+K = buscar. Se ignoran al escribir o con un diálogo abierto.
    function registerShortcuts(ref) {
        unregisterShortcuts();
        handler = e => {
            const t = e.target;
            const typing = t && (t.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName));
            const dialogOpen = document.querySelector('.mud-dialog') !== null;

            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
                if (dialogOpen) return;
                e.preventDefault();
                document.getElementById('global-search')?.focus();
            } else if (!typing && !dialogOpen && !e.ctrlKey && !e.metaKey && !e.altKey && e.key.toLowerCase() === 'n') {
                e.preventDefault();
                ref.invokeMethodAsync('OnShortcut', 'new');
            }
        };
        document.addEventListener('keydown', handler);
    }

    function unregisterShortcuts() {
        if (handler) document.removeEventListener('keydown', handler);
        handler = null;
    }

    return { isDark, toggleTheme, registerShortcuts, unregisterShortcuts };
})();
