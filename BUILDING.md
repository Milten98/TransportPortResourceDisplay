# Building Transport Port Resource Display

## One-time GitHub Actions setup

The public source repository does not contain Captain of Industry DLLs. The workflow reads the COI 0.7.3 reference archive from the maintainer's private repository at build time and verifies its SHA-256 before extraction.

### 1. Create a narrowly scoped read token

In GitHub, open **Settings → Developer settings → Personal access tokens → Fine-grained tokens → Generate new token**.

Configure it as follows:

- Token name: `TransportPortResourceDisplay CI`
- Resource owner: `Milten98`
- Expiration: choose a short practical lifetime and renew it when it expires.
- Repository access: **Only select repositories** → `COIModsProject`
- Repository permissions: **Contents: Read-only**. No write, Actions, administration, or organization permissions are needed.

Generate the token and copy it once. Treat it like a password. Do not paste it into a chat, commit it to the repository, or put it in workflow YAML.

### 2. Save it as a repository Actions secret

Open the public repository `Milten98/TransportPortResourceDisplay`, then:

**Settings → Secrets and variables → Actions → New repository secret**

- Name: `COI_PRIVATE_REPO_READ_TOKEN`
- Secret: paste the token generated in step 1.

Save it. The workflow references only this secret and never prints it.

### 3. Run the build

Open **Actions → Build Transport Port Resource Display (COI 0.7.3) → Run workflow → Run workflow**.

The workflow:
1. Checks out this public repository.
2. Checks out only the private reference archive from `COIModsProject`.
3. Verifies the archive SHA-256.
4. Builds the mod against COI 0.7.3.
5. Verifies and packages the legacy mod folder.
6. Uploads the ZIP as an Actions artifact and publishes a prerelease only if all preceding steps pass.

There is intentionally no `pull_request` trigger: untrusted pull-request code must never receive the private-repository token. Keep write access to this public repository limited to trusted maintainers.

## Local build

If the COI 0.7.3 managed assemblies are installed locally, build with:

```bash
dotnet build Mods/TransportPortResourceDisplay/Source/TransportPortResourceDisplay.csproj -c Release -p:ManagedDir="/path/to/COI/Managed"
```

The directory must contain the game-managed references listed in the project file. Do not upload or commit the game DLLs.

## What a successful CI build means

A green workflow confirms compilation and ZIP integrity. It does not confirm that the mod behaves correctly in-game. The 0.3.5 icon-positioning change still requires an in-game test on COI 0.7.3 before it should be treated as verified.
