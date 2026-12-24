# EasyFortniteStats ImageAPI

This is the internal API written in C# to generate the images for the [EasyFortniteStats Discord Bot](https://easyfnstats.com).

## Usage

This api isn't intended to be used in any other Discord related projects. Also commercial use is not allowed. This project can be used in following cases:

- Private non-commercial use
- Public non-commercial projects (with credit)
- Educational use
- Open source projects (with credit)

## Releases

Pull requests, pushes to `main` and manual runs validate the Docker build.
To publish, push a version tag on the tested commit. The workflow rejects
invalid `v*` tags before building.

| Git tag example | Image tags | GitHub release |
| --- | --- | --- |
| `v1.2.3-beta.1` | `1.2.3-beta.1`, `beta`, `sha-<short SHA>` | Prerelease |
| `v1.2.3` | `1.2.3`, `1.2`, `stable`, `latest`, `sha-<short SHA>` | Stable |

```sh
git tag v1.2.3-beta.1 HEAD
git push origin v1.2.3-beta.1
# To release the same revision as stable
git tag v1.2.3 'v1.2.3-beta.1^{commit}'
git push origin v1.2.3
```

The workflow publishes `ghcr.io/easyfortnitestats/image-api` for
`linux/amd64` using the repository's `GITHUB_TOKEN`. Pin the digest from
the Actions run summary for deployment.

The old `beta` and `stable` branches still contain their own Docker Hub
workflow until retired. Stop pushing to them and remove this repository's
access to the old Docker Hub credentials when switching over.
