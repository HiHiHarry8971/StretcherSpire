# Third-party notices

## AlphaDefect-Public

This project builds on AlphaDefect-Public (https://github.com/hmty-CHEN/AlphaDefect-Public), pinned at commit
`51b6ccba61d181740a040be0d76874a8f72ad544`. Its code is not copied into this repository: `scripts/setup_windows.ps1`
downloads it. `patches/upstream-windows-env.patch` modifies one upstream file (`game-v0.114.0/python/sts2env/env.py`)
and carries a few lines of it as diff context. The network weights are downloaded from that project's releases.

AlphaDefect-Public is released under the MIT license by its authors. Its own NOTICE.md lists the third-party material
it contains (game-derived content tables, the spire-mentor rules core, Spire Codex statistics); read it before
redistributing anything from that repository.

Please cite their paper when you use this work:

```bibtex
@misc{chen2026alphadefect,
  title         = {AlphaDefect: Expert-Level AI for Slay the Spire 2},
  author        = {Chen, Qiyue and Yu, Taian and Komiyama, Junpei and Huang, Haobo},
  year          = {2026},
  eprint        = {2611.31076},
  archivePrefix = {arXiv},
  primaryClass  = {cs.AI},
  doi           = {10.48550/arXiv.2611.31076},
  url           = {https://arxiv.org/abs/2611.31076}
}
```

## Slay the Spire 2

Slay the Spire 2 is a game by Mega Crit. This repository contains no game files, assets or decompiled game code.
Users need their own copy of the game.
