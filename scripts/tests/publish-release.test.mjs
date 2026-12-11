// Tests for scripts/publish-release.mjs against in-process fakes of the Gitea and GitHub release APIs.
//   node --test scripts/tests/publish-release.test.mjs

import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { mkdtemp, mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import {
    ChecksumFileName,
    GitHubClient,
    GiteaClient,
    collectAssets,
    detectHost,
    extractReleaseNotes,
    parseArguments,
    publishRelease,
    resolveTarget,
    run,
    writeChecksums
} from '../publish-release.mjs';

const changelog = `# Changelog

## [Unreleased]

### Added

- Something new.

## [0.1.0-preview.31] - 2026-12-05

### Fixed

- A fix.

## [0.1.0-preview.3] - 2026-01-01

- Old.

[Unreleased]: https://example.invalid/compare
`;

test('extractReleaseNotes returns the section for the version', () => {
    assert.equal(extractReleaseNotes(changelog, '0.1.0-preview.31'), '### Fixed\n\n- A fix.');
});

test('extractReleaseNotes leaves out the changelog draft marker', () => {
    const drafted = changelog.replace('## [0.1.0-preview.31] - 2026-12-05\n', '## [0.1.0-preview.31] - 2026-12-05\n\n<!-- changelog-draft: 0123456789abcdef -->\n');
    assert.equal(extractReleaseNotes(drafted, '0.1.0-preview.31'), '### Fixed\n\n- A fix.');
});

test('extractReleaseNotes matches the version exactly', () => {
    assert.equal(extractReleaseNotes(changelog, '0.1.0-preview.3'), '- Old.');
});

test('extractReleaseNotes falls back to Unreleased, then to a title', () => {
    assert.equal(extractReleaseNotes(changelog, '0.2.0'), '### Added\n\n- Something new.');
    assert.equal(extractReleaseNotes('# Changelog\n', '0.2.0'), 'PlasmaBuild 0.2.0');
});

test('parseArguments requires a tag and an assets directory', () => {
    assert.throws(() => parseArguments(['--assets', 'out']), /--tag/);
    assert.throws(() => parseArguments(['--tag', 'v1']), /--assets/);
    assert.throws(() => parseArguments(['--tag', 'v1', '--assets', 'out', '--bogus']), /Unknown argument/);
    assert.deepEqual(parseArguments(['--tag', 'v1', '--assets', 'out', '--dry-run']),
        { changelog: 'CHANGELOG.md', dryRun: true, tag: 'v1', assets: 'out' });
    assert.equal(parseArguments(['--tag', 'v1', '--assets', 'out', '--host', 'github']).host, 'github');
    assert.throws(() => parseArguments(['--tag', 'v1', '--assets', 'out', '--host', 'gitlab']), /--host/);
});

test('detectHost picks github only for github.com with GITHUB_API_URL set', () => {
    assert.equal(detectHost({ server: 'https://github.com', apiUrl: 'https://api.github.com' }), 'github');
    assert.equal(detectHost({ server: 'https://GitHub.com/', apiUrl: 'https://api.github.com' }), 'github');
    assert.equal(detectHost({ server: 'https://github.com' }), 'gitea');
    assert.equal(detectHost({ server: 'https://gitea.example.com', apiUrl: 'https://gitea.example.com/api/v1' }), 'gitea');
    assert.equal(detectHost({ apiUrl: 'https://api.github.com' }), 'gitea');
});

test('resolveTarget reads the environment for each host', () => {
    const githubEnv = {
        GITHUB_SERVER_URL: 'https://github.com',
        GITHUB_API_URL: 'https://api.github.com',
        GITHUB_REPOSITORY: 'owner/repo',
        GITHUB_TOKEN: 'workflow'
    };
    assert.deepEqual(resolveTarget({}, githubEnv),
        { host: 'github', repository: 'owner/repo', apiUrl: 'https://api.github.com', token: 'workflow' });
    assert.equal(resolveTarget({}, { ...githubEnv, RELEASE_TOKEN: 'release' }).token, 'release');

    const giteaEnv = {
        GITHUB_SERVER_URL: 'https://gitea.example.com',
        GITHUB_API_URL: 'https://gitea.example.com/api/v1',
        GITHUB_REPOSITORY: 'owner/repo',
        GITEA_TOKEN: 'gitea'
    };
    assert.deepEqual(resolveTarget({}, giteaEnv),
        { host: 'gitea', repository: 'owner/repo', server: 'https://gitea.example.com', token: 'gitea' });
    assert.equal(resolveTarget({ host: 'github' }, giteaEnv).host, 'github');
    assert.equal(resolveTarget({ host: 'github' }, {}).apiUrl, 'https://api.github.com');
});

test('GitHubClient explains missing settings', () => {
    assert.throws(() => new GitHubClient({ repository: 'ab', token: 't' }), /repository/);
    assert.throws(() => new GitHubClient({ repository: 'a/b' }), /RELEASE_TOKEN/);
});

test('run --dry-run reports the host and assets without a token or network', async () => {
    const directory = await mkdtemp(path.join(tmpdir(), 'pb-release-'));
    try {
        const changelogFile = path.join(directory, 'CHANGELOG.md');
        await writeFile(changelogFile, changelog);
        const assetsDirectory = path.join(directory, 'assets');
        await mkdir(assetsDirectory);
        await writeFile(path.join(assetsDirectory, 'PlasmaBuild.zip'), 'zip');
        const fetchImpl = () => { throw new Error('A dry run must not use the network.'); };
        const argv = ['--tag', 'v0.1.0-preview.31', '--assets', assetsDirectory, '--changelog', changelogFile, '--dry-run'];

        const githubOutput = [];
        await run(argv, {
            env: { GITHUB_SERVER_URL: 'https://github.com', GITHUB_API_URL: 'https://api.github.com', GITHUB_REPOSITORY: 'owner/repo' },
            log: line => githubOutput.push(line),
            fetchImpl
        });
        assert.deepEqual(githubOutput, [
            'Release v0.1.0-preview.31 (prerelease)',
            'Host: github (https://api.github.com, owner/repo)',
            '### Fixed\n\n- A fix.',
            '  PlasmaBuild.zip',
            `  ${ChecksumFileName}`
        ]);

        const giteaOutput = [];
        await run([...argv.slice(0, 1), 'v1.0.0', ...argv.slice(2)], {
            env: { GITHUB_SERVER_URL: 'https://gitea.example.com', GITHUB_API_URL: 'https://gitea.example.com/api/v1', GITHUB_REPOSITORY: 'owner/repo' },
            log: line => giteaOutput.push(line),
            fetchImpl
        });
        assert.equal(giteaOutput[0], 'Release v1.0.0 (release)');
        assert.equal(giteaOutput[1], 'Host: gitea (https://gitea.example.com, owner/repo)');
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test('GiteaClient explains missing settings', () => {
    assert.throws(() => new GiteaClient({ repository: 'a/b', token: 't' }), /server/);
    assert.throws(() => new GiteaClient({ server: 'http://x', repository: 'ab', token: 't' }), /repository/);
    assert.throws(() => new GiteaClient({ server: 'http://x', repository: 'a/b' }), /RELEASE_TOKEN/);
});

test('collectAssets flattens directories and rejects duplicate names', async () => {
    const directory = await mkdtemp(path.join(tmpdir(), 'pb-release-'));
    try {
        await mkdir(path.join(directory, 'release-win-x64'));
        await writeFile(path.join(directory, 'release-win-x64', 'b.zip'), 'b');
        await writeFile(path.join(directory, 'a.tar.gz'), 'a');
        await writeFile(path.join(directory, ChecksumFileName), 'stale');
        const assets = await collectAssets(directory);
        assert.deepEqual(assets.map(asset => asset.name), ['a.tar.gz', 'b.zip']);

        const checksums = await writeChecksums(assets, directory);
        const content = await readFile(checksums.path, 'utf8');
        assert.match(content, /^ca978112ca1bbdcafac231b39a23dc4da786eff8147c4e72b9807785afee48bb {2}a\.tar\.gz$/m);

        await mkdir(path.join(directory, 'other'));
        await writeFile(path.join(directory, 'other', 'a.tar.gz'), 'again');
        await assert.rejects(collectAssets(directory), /Two release assets/);
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

// A fake Gitea that keeps releases and assets in memory and records every request.
async function startFakeGitea() {
    const state = { releases: [], requests: [], nextId: 1 };
    const server = createServer(async (request, response) => {
        const chunks = [];
        for await (const chunk of request) chunks.push(chunk);
        const body = Buffer.concat(chunks);
        const url = new URL(request.url, 'http://localhost');
        state.requests.push({ method: request.method, path: url.pathname, authorization: request.headers.authorization });
        const send = (status, value) => {
            response.writeHead(status, { 'Content-Type': 'application/json' });
            response.end(value === undefined ? '' : JSON.stringify(value));
        };

        const prefix = '/api/v1/repos/owner/repo/releases';
        if (!url.pathname.startsWith(prefix)) return send(404, { message: 'not found' });
        const route = url.pathname.slice(prefix.length);
        let match;
        if (request.method === 'GET' && (match = route.match(/^\/tags\/(.+)$/))) {
            const release = state.releases.find(item => item.tag_name === decodeURIComponent(match[1]));
            return release ? send(200, release) : send(404, { message: 'not found' });
        }
        if (request.method === 'POST' && route === '') {
            const release = { ...JSON.parse(body), id: state.nextId++, assets: [] };
            state.releases.push(release);
            return send(201, release);
        }
        const release = state.releases.find(item => route.startsWith(`/${item.id}`));
        if (!release) return send(404, { message: 'not found' });
        if (request.method === 'PATCH' && route === `/${release.id}`) {
            Object.assign(release, JSON.parse(body));
            return send(200, release);
        }
        if (request.method === 'GET' && route === `/${release.id}/assets`) return send(200, release.assets);
        if (request.method === 'DELETE' && (match = route.match(/\/assets\/(\d+)$/))) {
            release.assets = release.assets.filter(asset => asset.id !== Number(match[1]));
            return send(204);
        }
        if (request.method === 'POST' && route === `/${release.id}/assets`) {
            assert.match(request.headers['content-type'], /^multipart\/form-data/);
            assert.match(body.toString(), /name="attachment"/);
            const asset = { id: state.nextId++, name: url.searchParams.get('name'), size: body.length, content: body.toString() };
            release.assets.push(asset);
            return send(201, asset);
        }
        return send(405, { message: 'unexpected' });
    });

    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    return { server, state, url: `http://127.0.0.1:${server.address().port}/` };
}

test('publishRelease creates a prerelease, uploads assets, and replaces them on a second run', async () => {
    const fake = await startFakeGitea();
    const directory = await mkdtemp(path.join(tmpdir(), 'pb-release-'));
    try {
        await writeFile(path.join(directory, 'PlasmaBuild.zip'), 'first');
        const client = new GiteaClient({ server: fake.url, repository: 'owner/repo', token: 'secret' });
        const assets = await collectAssets(directory);
        const quiet = () => {};

        await publishRelease({ client, tag: 'v0.1.0-preview.31', notes: 'Notes', assets, log: quiet });
        assert.equal(fake.state.releases.length, 1);
        const release = fake.state.releases[0];
        assert.equal(release.name, 'PlasmaBuild 0.1.0-preview.31');
        assert.equal(release.prerelease, true);
        assert.equal(release.body, 'Notes');
        assert.deepEqual(release.assets.map(asset => asset.name), ['PlasmaBuild.zip']);
        assert.ok(fake.state.requests.every(item => item.authorization === 'token secret'));

        await writeFile(path.join(directory, 'PlasmaBuild.zip'), 'second');
        await publishRelease({ client, tag: 'v0.1.0-preview.31', notes: 'Updated', assets, log: quiet });
        assert.equal(fake.state.releases.length, 1);
        assert.equal(release.body, 'Updated');
        assert.equal(release.assets.length, 1);
        assert.match(release.assets[0].content, /second/);
        assert.ok(fake.state.requests.some(item => item.method === 'DELETE'));
    } finally {
        fake.server.close();
        await rm(directory, { recursive: true, force: true });
    }
});

test('publishRelease marks versions without a suffix as releases', async () => {
    const fake = await startFakeGitea();
    try {
        const client = new GiteaClient({ server: fake.url, repository: 'owner/repo', token: 'secret' });
        await publishRelease({ client, tag: 'v1.0.0', notes: 'Stable', assets: [], log: () => {} });
        assert.equal(fake.state.releases[0].prerelease, false);
    } finally {
        fake.server.close();
    }
});

test('GiteaClient reports API errors with the status and message', async () => {
    const fake = await startFakeGitea();
    try {
        const client = new GiteaClient({ server: fake.url, repository: 'owner/repo', token: 'secret' });
        await assert.rejects(client.listAssets(99), /failed with 404/);
    } finally {
        fake.server.close();
    }
});


// A fake GitHub that serves both the REST API and the uploads host, keeping releases and assets in memory.
async function startFakeGitHub() {
    const state = { releases: [], requests: [], nextId: 1, origin: '' };
    const server = createServer(async (request, response) => {
        const chunks = [];
        for await (const chunk of request) chunks.push(chunk);
        const body = Buffer.concat(chunks);
        const url = new URL(request.url, 'http://localhost');
        state.requests.push({ method: request.method, path: url.pathname, headers: request.headers });
        const send = (status, value) => {
            response.writeHead(status, { 'Content-Type': 'application/json' });
            response.end(value === undefined ? '' : JSON.stringify(value));
        };
        const view = release => ({
            ...release,
            assets: undefined,
            upload_url: `${state.origin}/uploads/repos/owner/repo/releases/${release.id}/assets{?name,label}`,
            html_url: `${state.origin}/owner/repo/releases/tag/${release.tag_name}`
        });

        let match;
        if (request.method === 'POST' && (match = url.pathname.match(/^\/uploads\/repos\/owner\/repo\/releases\/(\d+)\/assets$/))) {
            const release = state.releases.find(item => item.id === Number(match[1]));
            if (!release) return send(404, { message: 'Not Found' });
            const name = url.searchParams.get('name');
            if (release.assets.some(asset => asset.name === name)) return send(422, { message: 'already_exists' });
            assert.equal(request.headers['content-type'], 'application/octet-stream');
            const asset = { id: state.nextId++, name, size: body.length, content: body.toString() };
            release.assets.push(asset);
            return send(201, asset);
        }

        const prefix = '/api/repos/owner/repo/releases';
        if (!url.pathname.startsWith(prefix)) return send(404, { message: 'Not Found' });
        const route = url.pathname.slice(prefix.length);
        if (request.method === 'GET' && (match = route.match(/^\/tags\/(.+)$/))) {
            const release = state.releases.find(item => item.tag_name === decodeURIComponent(match[1]));
            return release ? send(200, view(release)) : send(404, { message: 'Not Found' });
        }
        if (request.method === 'POST' && route === '') {
            const release = { ...JSON.parse(body), id: state.nextId++, assets: [] };
            state.releases.push(release);
            return send(201, view(release));
        }
        if (request.method === 'DELETE' && (match = route.match(/^\/assets\/(\d+)$/))) {
            for (const release of state.releases) release.assets = release.assets.filter(asset => asset.id !== Number(match[1]));
            return send(204);
        }
        const release = state.releases.find(item => route === `/${item.id}` || route.startsWith(`/${item.id}/`));
        if (!release) return send(404, { message: 'Not Found' });
        if (request.method === 'PATCH' && route === `/${release.id}`) {
            Object.assign(release, JSON.parse(body));
            return send(200, view(release));
        }
        if (request.method === 'GET' && route === `/${release.id}/assets`) {
            const perPage = Number(url.searchParams.get('per_page') ?? 30);
            const page = Number(url.searchParams.get('page') ?? 1);
            return send(200, release.assets.slice((page - 1) * perPage, page * perPage).map(({ content, ...asset }) => asset));
        }
        return send(405, { message: 'unexpected' });
    });

    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    state.origin = `http://127.0.0.1:${server.address().port}`;
    return { server, state, apiUrl: `${state.origin}/api` };
}

test('GitHub: publishRelease creates a prerelease, uploads to the upload URL, and replaces assets', async () => {
    const fake = await startFakeGitHub();
    const directory = await mkdtemp(path.join(tmpdir(), 'pb-release-'));
    try {
        await writeFile(path.join(directory, 'PlasmaBuild.zip'), 'first');
        await writeFile(path.join(directory, 'PlasmaBuild.tar.gz'), 'tar');
        // The uploads base is never used: the client follows the upload_url the release reports.
        const client = new GitHubClient({ apiUrl: fake.apiUrl, uploadsUrl: 'http://127.0.0.1:9/unused', repository: 'owner/repo', token: 'secret' });
        const assets = await collectAssets(directory);
        const quiet = () => {};

        const created = await publishRelease({ client, tag: 'v0.1.0-preview.32', notes: 'Notes', assets, log: quiet });
        assert.match(created.html_url, /releases\/tag\/v0\.1\.0-preview\.32$/);
        assert.equal(fake.state.releases.length, 1);
        const release = fake.state.releases[0];
        assert.equal(release.tag_name, 'v0.1.0-preview.32');
        assert.equal(release.name, 'PlasmaBuild 0.1.0-preview.32');
        assert.equal(release.prerelease, true);
        assert.equal(release.draft, false);
        assert.equal(release.body, 'Notes');
        assert.deepEqual(release.assets.map(asset => asset.name).sort(), ['PlasmaBuild.tar.gz', 'PlasmaBuild.zip']);
        assert.ok(fake.state.requests.every(item => item.headers.authorization === 'Bearer secret'));
        assert.ok(fake.state.requests.every(item => item.headers['x-github-api-version'] === '2022-11-28'));
        assert.ok(fake.state.requests.some(item => item.path.startsWith('/uploads/')));

        await writeFile(path.join(directory, 'PlasmaBuild.zip'), 'second');
        await publishRelease({ client, tag: 'v0.1.0-preview.32', notes: 'Updated', assets, log: quiet });
        assert.equal(fake.state.releases.length, 1);
        assert.equal(release.body, 'Updated');
        assert.equal(release.assets.length, 2);
        assert.match(release.assets.find(asset => asset.name === 'PlasmaBuild.zip').content, /second/);
        assert.ok(fake.state.requests.some(item => item.method === 'DELETE' && /^\/api\/repos\/owner\/repo\/releases\/assets\/\d+$/.test(item.path)));
    } finally {
        fake.server.close();
        await rm(directory, { recursive: true, force: true });
    }
});

test('GitHub: publishRelease marks versions without a suffix as releases', async () => {
    const fake = await startFakeGitHub();
    try {
        const client = new GitHubClient({ apiUrl: fake.apiUrl, repository: 'owner/repo', token: 'secret' });
        await publishRelease({ client, tag: 'v1.0.0', notes: 'Stable', assets: [], log: () => {} });
        assert.equal(fake.state.releases[0].prerelease, false);
    } finally {
        fake.server.close();
    }
});

test('GitHubClient lists every page of assets', async () => {
    const pages = [Array.from({ length: 100 }, (_, index) => ({ id: index, name: `a${index}` })), [{ id: 100, name: 'last' }]];
    const urls = [];
    const fetchImpl = async url => {
        urls.push(url);
        const page = Number(new URL(url).searchParams.get('page'));
        return new Response(JSON.stringify(pages[page - 1] ?? []), { status: 200 });
    };
    const client = new GitHubClient({ apiUrl: 'https://api.example.invalid', repository: 'owner/repo', token: 't', fetchImpl });
    const assets = await client.listAssets(7);
    assert.equal(assets.length, 101);
    assert.equal(urls.length, 2);
    assert.ok(urls.every(url => url.startsWith('https://api.example.invalid/repos/owner/repo/releases/7/assets?per_page=100')));
});

test('GitHubClient uploads to uploads.github.com when the release has no upload URL', async () => {
    const calls = [];
    const fetchImpl = async (url, init) => {
        calls.push({ url, init });
        return new Response('{}', { status: 201 });
    };
    const client = new GitHubClient({ repository: 'owner/repo', token: 't', fetchImpl });
    await client.uploadAsset(5, 'a b.zip', Buffer.from('x'));
    assert.equal(calls[0].url, 'https://uploads.github.com/repos/owner/repo/releases/5/assets?name=a%20b.zip');
    assert.equal(calls[0].init.headers['Content-Type'], 'application/octet-stream');
});

test('GitHubClient reports API errors with the status and message', async () => {
    const fake = await startFakeGitHub();
    try {
        const client = new GitHubClient({ apiUrl: fake.apiUrl, repository: 'owner/repo', token: 'secret' });
        await assert.rejects(client.updateRelease(99, {}), /failed with 404/);
    } finally {
        fake.server.close();
    }
});
