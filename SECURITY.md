# Security Policy

## Supported Versions

Only the latest release line gets security fixes. We ship them as a patch on the latest minor of the current major,
and we don't backport them to older majors. See the [release and support policy](docs/release-policy.md) for the
details.

| Version                           | Supported          |
|-----------------------------------|--------------------|
| Latest minor of the current major | :white_check_mark: |
| Older minors of the current major | :x:                |
| Older majors                      | :x:                |

## Reporting a Vulnerability

Please don't report a vulnerability in a public issue or pull request. Report it privately through
[GitHub's private vulnerability reporting](https://github.com/Beans-BV/dotnet-stellar-sdk/security/advisories/new)
instead (it's also the **Report a vulnerability** button on the repository's Security tab).

It helps if you include the SDK version and target framework you're on, what the problem is, how to reproduce it, and
what an attacker could do with it. Leave secret seeds, private keys and tokens out of the report.

We'll work out a fix with you privately, release it, and then publish a GitHub security advisory, crediting you if you
want us to. Please keep the details private until the advisory is out.

Vulnerabilities in the Stellar network or protocol itself belong in the
[Stellar Development Foundation's bug bounty program](https://stellar.org/grants-and-funding/bug-bounty), not here.
