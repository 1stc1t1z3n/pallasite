# Security

**Do not report vulnerabilities in public issues, discussions or pull requests.** That includes item duplication and
other exploits that a player could use on a running server.

Report them privately on GitHub: open the **Security** tab of the
[repository](https://github.com/1stc1t1z3n/pallasite) and choose **Report a vulnerability**. GitHub calls this
[private vulnerability reporting](https://docs.github.com/en/code-security/security-advisories/guidance-on-reporting-and-writing-information-about-vulnerabilities/privately-reporting-a-security-vulnerability).

If the button is not there, the option is not active yet. In that case open an issue that only asks for a private
contact, without any detail of the problem.

A useful report has:

- the commit you tested and how the server was configured;
- the steps to repeat it, or a failing test;
- what an attacker gains.

## What is supported

There is no release yet. Fixes go to `main` only.

## What is in scope

The code of this repository. Problems of the original client, of servers run by other people, or of
[Quantum Core X](https://github.com/MeikelLP/quantum-core-x) itself are not; for the last, use that project's own security
policy.

There is no bug bounty.
