import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import GithubSlugger from 'github-slugger';
import { marked } from 'marked';

const [, , output, version] = process.argv;
const source = fileURLToPath(new URL('../../docs/', import.meta.url));
const destination = join(output, 'docs');
const template = readFileSync(join(destination, 'index.html'), 'utf8');
const pages = new Map();

for (const file of readdirSync(source).sort().filter(name => name.endsWith('.md'))) {
    const id = file === 'README.md' ? 'index' : file.slice(0, -3);
    if (!/^[a-z0-9-]+$/.test(id) || pages.has(id)) throw Error(`Invalid page name: ${file}`);
    const slugger = new GithubSlugger();
    const renderer = new marked.Renderer();
    const anchors = [];
    renderer.heading = (text, level, raw) => {
        const slug = slugger.slug(raw);
        anchors.push(slug);
        return `<h${level} id="${slug}">${text}</h${level}>\n`;
    };
    const markdown = readFileSync(join(source, file), 'utf8').replaceAll('\r\n', '\n');
    const title = markdown.match(/^# (.+)\n/)?.[1];
    if (!title || /[<>&]/.test(title)) throw Error(`Start ${file} with a plain text title`);
    const html = marked.parse(markdown, { renderer, gfm: true }).replace(
        /href="(?:\.\/)?([\w-]+)\.md(?=["#])/g,
        (_, name) => `href="${name === 'README' ? 'index' : name}.html`);
    pages.set(id, { id, title, html, anchors });
}

// Check the GitHub links after rewriting them, before either site consumes the articles.
for (const page of pages.values()) {
    for (const [, href] of page.html.matchAll(/<a href="([^"]+)"/g)) {
        if (/^https?:\/\//.test(href)) continue;
        const [file, fragment] = href.split('#');
        const target = file ? pages.get(file.replace(/\.html$/, '')) : page;
        if (!target || (fragment && !target.anchors.includes(decodeURIComponent(fragment)))) {
            throw Error(`Broken link in ${page.id}: ${href}`);
        }
    }
}

const home = pages.get('index');
// The grouped links in the Markdown index determine sidebar and previous/next order.
const ordered = [{ ...home, group: 'Start' }];
let group;
for (const [, heading, id, label] of home.html.split('<h2 id="where-to-go-next">').at(-1).matchAll(/<h3 id="[^"]+">([^<]+)<\/h3>|<li><a href="([\w-]+)\.html">([^<]+)<\/a>/g)) {
    if (heading) group = heading;
    else if (group) ordered.push({ ...pages.get(id), group, label });
}
for (const id of pages.keys()) {
    if (ordered.filter(page => page.id === id).length !== 1) {
        throw Error(`Include ${id}.md once in the grouped guide list in docs/README.md`);
    }
}

for (const page of ordered) {
    const nav = ['<p class="nav-label">On this page</p>'];
    const sections = page.html.split(/(?=<h[12] id=")/).map(body => {
        const [, level, anchor, label] = body.match(/^<h([12]) id="([^"]+)">(.+?)<\/h[12]>/);
        nav.push(`<a href="#${anchor}">${label}</a>`);
        return `<section class="docs-section" id="${anchor}">\n${body.replace(`<h${level} id="${anchor}">`, `<h${level}>`)}</section>`;
    });
    let previous;
    for (const other of ordered) {
        if (other.group !== previous) nav.push(`<p class="nav-label">${other.group}</p>`);
        previous = other.group;
        const current = other === page ? ' aria-current="page"' : '';
        nav.push(`<a href="${other.id}.html"${current}>${other.label ?? other.title}</a>`);
    }
    const html = template.replace('<title>', `<title>${page.title} - `)
        .replace('<!-- navigation -->', () => nav.join('\n'))
        .replace('<!-- article -->', () => sections.join('\n'));
    writeFileSync(join(destination, page.id + '.html'), html);
}

writeFileSync(join(output, 'articles.json'), JSON.stringify({ version, pages: ordered }, null, 2) + '\n');
console.log(`Rendered and checked ${pages.size} Markdown pages for ${version}`);
