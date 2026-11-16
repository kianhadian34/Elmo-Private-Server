# Daiyan-Patcher

### How to use
1. Download the latest version of `daiyan.dll` and `launcher.exe` from the [releases page](https://github.com/raphaeIl/daiyan-patcher/releases) and place them into the game folder (`GF2Exilium\GF2 Game\`)
2. Run `launcher.exe` (**AS ADMINISTRATOR**)

### Want to compile it yourself?
- Clone the repo
- Install [rust](https://rust-lang.org/tools/install/)
- Run `cargo build --release`

### What does it patch, actually?
- Redirects Mica SDK HTTP from `*.sunborngame.com` to `https://127.0.0.1` (NTRSimulator on :443), so you don't need mitmproxy

### Thanks
This patcher is heavily inspired by [yoncodes](https://github.com/yoncodes)'s [sonetto-patch](https://github.com/yoncodes/sonetto-patch)
