(() => {
    const root = document.documentElement;
    const themeToggle = document.querySelector('#theme-toggle');
    const menuToggle = document.querySelector('#menu-toggle');
    const sidebar = document.querySelector('#sidebar');
    const search = document.querySelector('#docs-search');
    const navLinks = [...document.querySelectorAll('.sidebar nav a')];
    const sections = [...document.querySelectorAll('.docs-section')];

    // Bookmarks from the former single-page manual.
    if (document.getElementById('get-started')) {
        const moved = {
            overview: '#get-started', 'quick-start': '#install', 'rule-files': 'rules.html',
            modules: 'modules.html', targets: 'targets.html', workspaces: 'workspaces.html',
            'build-steps': 'build-steps.html', cli: 'cli.html', 'visual-studio': 'ide.html#visual-studio',
            'compile-database': 'ide.html#clangd-and-analysis-tools', 'incremental-builds': 'builds.html#incremental-builds',
            platforms: 'platforms.html', environment: 'troubleshooting.html#environment-variables',
            troubleshooting: 'troubleshooting.html', 'capability-status': 'platforms.html#status'
        };
        const anchor = location.hash.slice(1);
        if (Object.hasOwn(moved, anchor)) location.replace(moved[anchor]);
    }

    const savedTheme = localStorage.getItem('plasmabuild-docs-theme');
    if (savedTheme === 'light' || savedTheme === 'dark') {
        root.dataset.theme = savedTheme;
    }

    function updateThemeLabel() {
        const light = root.dataset.theme === 'light';
        themeToggle?.setAttribute('aria-label', light ? 'Switch to dark theme' : 'Switch to light theme');
    }

    themeToggle?.addEventListener('click', () => {
        root.dataset.theme = root.dataset.theme === 'light' ? 'dark' : 'light';
        localStorage.setItem('plasmabuild-docs-theme', root.dataset.theme);
        updateThemeLabel();
    });
    updateThemeLabel();

    menuToggle?.addEventListener('click', () => {
        const open = sidebar.classList.toggle('open');
        menuToggle.setAttribute('aria-expanded', String(open));
    });

    navLinks.forEach(link => link.addEventListener('click', () => {
        sidebar.classList.remove('open');
        menuToggle?.setAttribute('aria-expanded', 'false');
    }));

    document.querySelectorAll('pre').forEach(pre => {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'copy-button';
        button.textContent = 'Copy';
        button.setAttribute('aria-label', 'Copy code');
        button.addEventListener('click', async () => {
            const code = pre.querySelector('code')?.innerText ?? pre.innerText;
            try {
                await navigator.clipboard.writeText(code);
                button.textContent = 'Copied';
                window.setTimeout(() => { button.textContent = 'Copy'; }, 1400);
            } catch {
                button.textContent = 'Select';
            }
        });
        pre.dataset.copyReady = 'true';
        pre.append(button);
    });

    const observer = new IntersectionObserver(entries => {
        const visible = entries
            .filter(entry => entry.isIntersecting && !entry.target.classList.contains('search-hidden'))
            .sort((a, b) => b.intersectionRatio - a.intersectionRatio)[0];
        if (!visible) return;
        navLinks.forEach(link => link.classList.toggle('active', link.hash === `#${visible.target.id}`));
    }, { rootMargin: '-18% 0px -62%', threshold: [0, .15, .4] });
    sections.forEach(section => observer.observe(section));

    function filterDocs() {
        const query = search.value.trim().toLowerCase();
        let count = 0;
        sections.forEach(section => {
            const haystack = `${section.dataset.search ?? ''} ${section.innerText}`.toLowerCase();
            const match = !query || haystack.includes(query);
            section.classList.toggle('search-hidden', !match);
            const link = navLinks.find(item => item.hash === `#${section.id}`);
            if (link) link.hidden = !match;
            if (match) count++;
        });
        document.querySelector('#no-results').hidden = count !== 0;
        document.querySelectorAll('.nav-label').forEach(label => {
            const links = [];
            let sibling = label.nextElementSibling;
            while (sibling && !sibling.classList.contains('nav-label')) {
                if (sibling.matches('a')) links.push(sibling);
                sibling = sibling.nextElementSibling;
            }
            label.hidden = links.length > 0 && links.every(link => link.hidden);
        });
    }
    search?.addEventListener('input', filterDocs);

    document.addEventListener('keydown', event => {
        if (event.key === '/' && document.activeElement !== search && !event.ctrlKey && !event.metaKey && !event.altKey) {
            event.preventDefault();
            search.focus();
        }
        if (event.key === 'Escape') {
            search.blur();
            sidebar.classList.remove('open');
            menuToggle?.setAttribute('aria-expanded', 'false');
        }
    });
})();
