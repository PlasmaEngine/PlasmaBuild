#!/usr/bin/env node
// Publishes a release and its assets through the GitHub Releases API or the Gitea API (Forgejo uses the same API),
// depending on which host runs it.
//
//   node scripts/publish-release.mjs --tag v0.1.0-preview.31 --assets release-assets
//       [--changelog CHANGELOG.md] [--host github|gitea] [--server https://gitea.example.com]
//       [--repository owner/name] [--dry-run]
//
// The server and repository default to GITHUB_SERVER_URL and GITHUB_REPOSITORY, which GitHub Actions and Gitea
// Actions both set. The host defaults to github when GITHUB_API_URL is set and the server is github.com, and to gitea
// otherwise. On GitHub the API is GITHUB_API_URL (https://api.github.com by default) and assets go to the upload URL
// the release reports (uploads.github.com). The token comes from RELEASE_TOKEN, or GITHUB_TOKEN on GitHub and
// GITEA_TOKEN on Gitea. The release notes are the CHANGELOG.md section for the version, or the Unreleased section
// when there is none; versions with a "-" suffix are prereleases. A SHA256SUMS.txt covering every asset is uploaded
// too. Running it again for the same tag updates the release and replaces assets with the same name.

import { createHash } from 'node:crypto';
import { readFile, readdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

export const ChecksumFileName = 'SHA256SUMS.txt';

export function parseArguments(argv) {
    const options = { changelog: 'CHANGELOG.md', dryRun: false };
    for (let index = 0; index < argv.length; index++) {
        const argument = argv[index];
        const value = () => {
            const next = argv[++index];
            if (next === undefined) throw new Error(`${argument} needs a value.`);
            return next;
        };
        switch (argument) {
            case '--tag': options.tag = value(); break;
            case '--assets': options.assets = value(); break;
            case '--changelog': options.changelog = value(); break;
            case '--host': {
                const host = value();
                if (host !== 'github' && host !== 'gitea') throw new Error(`--host must be github or gitea, not ${host}.`);
                options.host = host;
                break;
            }
            case '--server': options.server = value(); break;
            case '--repository': options.repository = value(); break;
            case '--dry-run': options.dryRun = true; break;
            default: throw new Error(`Unknown argument: ${argument}`);
        }
    }

    if (!options.tag) throw new Error('--tag is required.');
    if (!options.assets) throw new Error('--assets is required.');
    return options;
}

/**
 * Returns the body of the "## [version]" section of a Keep a Changelog file, or of "## [Unreleased]" when the
 * version has no section yet.
 */
export function extractReleaseNotes(changelog, version) {
    const lines = changelog.split(/\r?\n/);
    const findSection = name => lines.findIndex(line => line.startsWith(`## [${name}]`));
    let start = findSection(version);
    if (start < 0) start = findSection('Unreleased');
    if (start < 0) return `PlasmaBuild ${version}`;

    let end = lines.findIndex((line, index) => index > start && (line.startsWith('## ') || /^\[[^\]]+\]:\s/.test(line)));
    if (end < 0) end = lines.length;
    // HTML comments, such as the marker scripts/New-ChangelogDraft.ps1 leaves, are not part of the notes.
    const body = lines.slice(start + 1, end).join('\n').replace(/<!--[\s\S]*?-->\n?/g, '').trim();
    return body.length > 0 ? body : `PlasmaBuild ${version}`;
}

/**
 * Lists the files under a directory (recursively) as release assets, by file name.
 */
export async function collectAssets(directory) {
    const entries = await readdir(directory, { recursive: true, withFileTypes: true });
    const assets = entries
        .filter(entry => entry.isFile() && entry.name !== ChecksumFileName)
        .map(entry => ({ name: entry.name, path: path.join(entry.parentPath ?? entry.path, entry.name) }))
        .sort((a, b) => a.name.localeCompare(b.name));

    const seen = new Set();
    for (const asset of assets) {
        if (seen.has(asset.name)) throw new Error(`Two release assets are named ${asset.name}.`);
        seen.add(asset.name);
    }

    return assets;
}

/**
 * Writes SHA256SUMS.txt (sha256sum format) for the assets into the directory and returns it as an asset.
 */
export async function writeChecksums(assets, directory) {
    const lines = [];
    for (const asset of assets) {
        const hash = createHash('sha256').update(await readFile(asset.path)).digest('hex');
        lines.push(`${hash}  ${asset.name}`);
    }

    const file = path.join(directory, ChecksumFileName);
    await writeFile(file, lines.join('\n') + '\n');
    return { name: ChecksumFileName, path: file };
}

export class GiteaClient {
    constructor({ server, repository, token, fetchImpl = globalThis.fetch }) {
        if (!server) throw new Error('The server URL is unknown; pass --server or set GITHUB_SERVER_URL.');
        if (!repository || !repository.includes('/')) throw new Error('The repository is unknown; pass --repository owner/name or set GITHUB_REPOSITORY.');
        if (!token) throw new Error('Set RELEASE_TOKEN (or GITEA_TOKEN) to a token that can write releases.');
        const [owner, name] = repository.split('/');
        this.base = `${server.replace(/\/+$/, '')}/api/v1/repos/${encodeURIComponent(owner)}/${encodeURIComponent(name)}`;
        this.token = token;
        this.fetch = fetchImpl;
    }

    async request(method, route, { json, body, allowNotFound = false } = {}) {
        const headers = { Authorization: `token ${this.token}`, Accept: 'application/json' };
        if (json !== undefined) {
            headers['Content-Type'] = 'application/json';
            body = JSON.stringify(json);
        }

        const url = `${this.base}${route}`;
        const response = await this.fetch(url, { method, headers, body });
        if (allowNotFound && response.status === 404) return null;
        if (!response.ok) throw new Error(`${method} ${url} failed with ${response.status}: ${await response.text()}`);
        const text = await response.text();
        return text.length > 0 ? JSON.parse(text) : null;
    }

    getReleaseByTag(tag) {
        return this.request('GET', `/releases/tags/${encodeURIComponent(tag)}`, { allowNotFound: true });
    }

    createRelease(release) {
        return this.request('POST', '/releases', { json: release });
    }

    updateRelease(id, release) {
        return this.request('PATCH', `/releases/${id}`, { json: release });
    }

    listAssets(id) {
        return this.request('GET', `/releases/${id}/assets`);
    }

    deleteAsset(id, assetId) {
        return this.request('DELETE', `/releases/${id}/assets/${assetId}`);
    }

    uploadAsset(id, name, content) {
        const form = new FormData();
        form.append('attachment', new Blob([content]), name);
        return this.request('POST', `/releases/${id}/assets?name=${encodeURIComponent(name)}`, { body: form });
    }
}

export const GitHubApiUrl = 'https://api.github.com';
export const GitHubUploadsUrl = 'https://uploads.github.com';

/**
 * Picks the release host: github when GITHUB_API_URL is set and the server is github.com, gitea otherwise. Gitea
 * Actions sets GITHUB_API_URL too, so the server decides.
 */
export function detectHost({ server, apiUrl }) {
    if (!apiUrl || !server) return 'gitea';
    try {
        return new URL(server).hostname.toLowerCase() === 'github.com' ? 'github' : 'gitea';
    } catch {
        return 'gitea';
    }
}

export class GitHubClient {
    constructor({ apiUrl = GitHubApiUrl, uploadsUrl = GitHubUploadsUrl, repository, token, fetchImpl = globalThis.fetch }) {
        if (!repository || !repository.includes('/')) throw new Error('The repository is unknown; pass --repository owner/name or set GITHUB_REPOSITORY.');
        if (!token) throw new Error('Set RELEASE_TOKEN (or GITHUB_TOKEN) to a token that can write releases.');
        const [owner, name] = repository.split('/');
        const repositoryPath = `/repos/${encodeURIComponent(owner)}/${encodeURIComponent(name)}`;
        this.base = `${apiUrl.replace(/\/+$/, '')}${repositoryPath}`;
        this.uploadsBase = `${uploadsUrl.replace(/\/+$/, '')}${repositoryPath}`;
        this.token = token;
        this.fetch = fetchImpl;
        this.uploadUrls = new Map();
    }

    async request(method, url, { json, body, contentType, allowNotFound = false } = {}) {
        const headers = {
            Authorization: `Bearer ${this.token}`,
            Accept: 'application/vnd.github+json',
            'X-GitHub-Api-Version': '2022-11-28'
        };
        if (json !== undefined) {
            headers['Content-Type'] = 'application/json';
            body = JSON.stringify(json);
        } else if (contentType) {
            headers['Content-Type'] = contentType;
        }

        const response = await this.fetch(url, { method, headers, body });
        if (allowNotFound && response.status === 404) return null;
        if (!response.ok) throw new Error(`${method} ${url} failed with ${response.status}: ${await response.text()}`);
        const text = await response.text();
        return text.length > 0 ? JSON.parse(text) : null;
    }

    remember(release) {
        // upload_url is a URI template such as https://uploads.github.com/repos/o/r/releases/1/assets{?name,label}.
        if (release?.id !== undefined && typeof release.upload_url === 'string') {
            this.uploadUrls.set(release.id, release.upload_url.replace(/\{[^}]*\}$/, ''));
        }
        return release;
    }

    async getReleaseByTag(tag) {
        return this.remember(await this.request('GET', `${this.base}/releases/tags/${encodeURIComponent(tag)}`, { allowNotFound: true }));
    }

    async createRelease(release) {
        return this.remember(await this.request('POST', `${this.base}/releases`, { json: release }));
    }

    async updateRelease(id, release) {
        return this.remember(await this.request('PATCH', `${this.base}/releases/${id}`, { json: release }));
    }

    async listAssets(id) {
        const assets = [];
        for (let page = 1; ; page++) {
            const batch = (await this.request('GET', `${this.base}/releases/${id}/assets?per_page=100&page=${page}`)) ?? [];
            assets.push(...batch);
            if (batch.length < 100) return assets;
        }
    }

    deleteAsset(id, assetId) {
        return this.request('DELETE', `${this.base}/releases/assets/${assetId}`);
    }

    uploadAsset(id, name, content) {
        const target = this.uploadUrls.get(id) ?? `${this.uploadsBase}/releases/${id}/assets`;
        return this.request('POST', `${target}?name=${encodeURIComponent(name)}`, { body: content, contentType: 'application/octet-stream' });
    }
}

/**
 * Creates or updates the release for a tag and uploads the assets, replacing assets with the same name.
 */
export async function publishRelease({ client, tag, notes, assets, log = console.log }) {
    const version = tag.replace(/^v/, '');
    const release = {
        tag_name: tag,
        name: `PlasmaBuild ${version}`,
        body: notes,
        draft: false,
        prerelease: version.includes('-')
    };

    let published = await client.getReleaseByTag(tag);
    if (published) {
        log(`Updating release ${published.id} for ${tag}.`);
        published = (await client.updateRelease(published.id, release)) ?? published;
    } else {
        log(`Creating the release for ${tag}.`);
        published = await client.createRelease(release);
    }

    const existing = (await client.listAssets(published.id)) ?? [];
    for (const asset of assets) {
        const previous = existing.find(item => item.name === asset.name);
        if (previous) {
            log(`Replacing ${asset.name}.`);
            await client.deleteAsset(published.id, previous.id);
        } else {
            log(`Uploading ${asset.name}.`);
        }

        await client.uploadAsset(published.id, asset.name, await readFile(asset.path));
    }

    return published;
}

/**
 * Resolves the host, API location and repository from the options and the environment.
 */
export function resolveTarget(options, env = process.env) {
    const server = options.server ?? env.GITHUB_SERVER_URL;
    const repository = options.repository ?? env.GITHUB_REPOSITORY;
    const host = options.host ?? detectHost({ server, apiUrl: env.GITHUB_API_URL });
    if (host === 'github') {
        return { host, repository, apiUrl: env.GITHUB_API_URL || GitHubApiUrl, token: env.RELEASE_TOKEN || env.GITHUB_TOKEN };
    }
    return { host, repository, server, token: env.RELEASE_TOKEN || env.GITEA_TOKEN };
}

export function createClient(target, fetchImpl) {
    return target.host === 'github'
        ? new GitHubClient({ apiUrl: target.apiUrl, repository: target.repository, token: target.token, fetchImpl })
        : new GiteaClient({ server: target.server, repository: target.repository, token: target.token, fetchImpl });
}

export async function run(argv, { env = process.env, log = console.log, fetchImpl } = {}) {
    const options = parseArguments(argv);
    const version = options.tag.replace(/^v/, '');
    const changelog = await readFile(options.changelog, 'utf8').catch(() => '');
    const notes = extractReleaseNotes(changelog, version);
    const assets = await collectAssets(options.assets);
    if (assets.length === 0) throw new Error(`No release assets were found in ${options.assets}.`);
    assets.push(await writeChecksums(assets, options.assets));
    const target = resolveTarget(options, env);

    if (options.dryRun) {
        const location = target.host === 'github' ? target.apiUrl : (target.server ?? 'unknown server');
        log(`Release ${options.tag} (${version.includes('-') ? 'prerelease' : 'release'})`);
        log(`Host: ${target.host} (${location}, ${target.repository ?? 'unknown repository'})`);
        log(notes);
        for (const asset of assets) log(`  ${asset.name}`);
        return null;
    }

    const client = createClient(target, fetchImpl);
    const release = await publishRelease({ client, tag: options.tag, notes, assets, log });
    log(`Published ${options.tag}${release?.html_url ? `: ${release.html_url}` : '.'}`);
    return release;
}

async function main() {
    await run(process.argv.slice(2));
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
    main().catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}
