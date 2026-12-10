# Instar

An *instar* is each stage between an insect's moults: the same creature in a changed form. Here, each mutant is an instar of your code.

A side project exploring mechanisms for a mutation testing framework: F# first, ideally
"universal" across .NET languages and possibly beyond.

Status: building v0.1. M0, the foundations (layout, CLI shell, packaging, CI), is done; M1, the F# engine as a
product, is next ([milestones](docs/milestones/)). The proofs of concept are in `poc/<name>/`, their synthesis in
[docs/synthesis.md](docs/synthesis.md), and the product plan in [docs/product-plan.md](docs/product-plan.md).
The original ideas are in [docs/brainstorm.md](docs/brainstorm.md).

Prior research and the acceptance benchmark live in the sibling repo
`../fsharp-mutate-research` (`samples/EdgeCases`, `tools/compare/compare.fsx`, `tools/sandbox`).

## Licence

[MIT](LICENSE). Contributions are accepted under the
[Developer Certificate of Origin](https://developercertificate.org/): sign off each commit (`git commit -s`).
See [CONTRIBUTING.md](CONTRIBUTING.md) for building, testing and conventions.
