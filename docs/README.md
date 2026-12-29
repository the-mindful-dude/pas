# PAS Documentation

This repository combines PAS-specific project documentation with inherited SwarmUI user and feature documentation.

## PAS project and development

- [PAS README](/README.md) introduces the project, current status, and development entry points.
- [Architecture](/docs/ARCHITECTURE.md) explains the inherited application structure, Desktop shell, module ownership, and intended PAS architecture.
- [Repository Baseline](/docs/REPOSITORY_BASELINE.md) records the verified tracked tree, generation flow, persistence and CI coverage.
- [Identifier Migration Manifest](/docs/IDENTIFIER_MIGRATION.md) classifies inherited names and defines the safe rename scope and compatibility allowlist.
- [Development Policy](/docs/DEVELOPMENT_POLICY.md) defines mandatory engineering, modularity, testing, security, and branch rules.
- [Development Roadmap](/TODO.md) defines the ordered implementation phases, dependencies, checklists and issue-tracking requirements.
- [Agent Instructions](/AGENTS.md) provides the operational rules for contributors and automated agents.
- [Contributing](/CONTRIBUTING.md) explains the contribution and review workflow.

## Inherited SwarmUI usage documentation

The following documents describe capabilities inherited from the SwarmUI foundation. Their instructions may refer to upstream SwarmUI behavior and should be checked against the PAS revision before being treated as PAS-specific guarantees.

- [Basic Usage](/docs/Basic%20Usage.md) to learn how to get started.
- [Why Use Swarm](/docs/Why%20Use%20Swarm.md) for an overview of SwarmUI's capabilities.
- [Advanced Usage](/docs/Advanced%20Usage.md) for advanced topics such as external-device access and ComfyUI workflows.
- [Features](/docs/Features/README.md) for a list of specific SwarmUI features and usage instructions.
- Environment-related documentation:
    - [Docker](/docs/Docker.md) for using SwarmUI inside a Docker container.
    - [Using More GPUs](/docs/Using%20More%20GPUs.md) for splitting generations between multiple GPUs.
    - [Sharing Your Swarm](/docs/Sharing%20Your%20Swarm.md) for sharing a SwarmUI instance with others.
    - [AMD Radeon GPUs](/docs/AMD%20Radeon%20GPUs.md) for AMD GPU setup.
- [Model Support](/docs/Model%20Support.md) for supported image model types.
    - [Video Model Support](/docs/Video%20Model%20Support.md) for supported video model types.
    - [Audio Model Support](/docs/Audio%20Model%20Support.md) for supported audio model types.
- [Command line arguments](/docs/Command%20Line%20Arguments.md) for available command-line options.
- [Extensions](/docs/Extensions.md) for installing and using extensions.
    - [Making Extensions](/docs/Making%20Extensions.md) for extension development.
    - [ComfyUI Backend Extension](/src/BuiltinExtensions/ComfyUIBackend/README.md).
    - [Auto WebUI Backend Extension](/src/BuiltinExtensions/AutoWebUIBackend/README.md).
- [API](/docs/API.md) for the HTTP and WebSocket API.
- [Image Metadata Format](/docs/Image%20Metadata%20Format.md) for generated image metadata.
- [Privacy](/docs/Privacy.md) for inherited privacy notes.
- [Troubleshooting](/docs/Troubleshooting.md) for common issues.

## Documentation maintenance

When PAS changes behavior, configuration, architecture, installation, or developer workflows, update the PAS-specific documentation in the same change. Keep inherited SwarmUI instructions clearly distinguished from PAS-specific guarantees.
