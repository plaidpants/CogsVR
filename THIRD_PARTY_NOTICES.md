# Third-Party Notices

CogsVR includes the following third-party libraries (in `Assets/Plugins/CogsExtractor/` and
`Assets/Resources/`), which are built into the Quest APK. Each is used under the license named below.
Versions and copyright lines are taken from the assemblies themselves.

*Cogs* itself is not included: no game assets, levels, text, audio or code from *Cogs* are in this
repository or its releases. Players supply their own copy of `Cogs_Data`.

| Component | Version | Used for | License | Copyright / author | Source |
| :--- | :--- | :--- | :--- | :--- | :--- |
| AssetsTools.NET | — | Reading Unity asset files | MIT | nesrak1 | https://github.com/nesrak1/AssetsTools.NET |
| AssetsTools.NET.Texture | 1.0.0 | Decoding Unity textures | MIT | nesrak1 | https://github.com/nesrak1/AssetsTools.NET |
| AssetRipper.TextureDecoder | 1.3.0 | Texture format decoding | MIT | Copyright (c) 2022 - 2023 ds5678 | https://github.com/AssetRipper/TextureDecoder |
| Fmod5Sharp | 2.0.2 | Decoding FMOD (FSB5) audio banks | MIT | SamboyCoding | https://github.com/SamboyCoding/Fmod5Sharp |
| OggVorbisEncoder | 1.2.2 | Writing Ogg Vorbis (used by Fmod5Sharp) | MIT | Steve Lillis | https://github.com/SteveLillis/.NET-Ogg-Vorbis-Encoder |
| NAudio.Core | 2.2.1 | Writing WAV (used by Fmod5Sharp) | MIT | © Mark Heath 2023 | https://github.com/naudio/NAudio |
| IndexRange | 1.1.0 | Index/Range support (used by Fmod5Sharp) | MIT | Copyright 2019–2025 Bradley Grainger | https://github.com/bgrainger/IndexRange |
| StbImageSharp | 2.30.16 | Image decoding (used by AssetsTools.NET.Texture) | Public Domain or MIT (used under MIT) | StbImageSharp Team | https://github.com/StbSharp/StbImageSharp |
| StbImageWriteSharp | 1.16.7 | Writing PNG files | Public Domain | StbImageWriteSharp Team | https://github.com/StbSharp/StbImageWriteSharp |
| System.Half (NuGet "Half") | 1.0.0 | Half-precision floats (used by the texture decoders) | MIT (original code public domain) | Ladislav Lang, Joannes Vermorel; packaged by Qingfeng Xia | https://github.com/qingfengxia/System.Half |
| Microsoft.Bcl.AsyncInterfaces | 8.0.0 | .NET support library | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| Microsoft.Bcl.Memory | 9.0.0 | .NET support library | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.Runtime.CompilerServices.Unsafe | 6.0.0 | .NET support library | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.Text.Encodings.Web | 6.0.0 | .NET support library | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.Text.Json | 6.0.35 | .NET support library (used by Fmod5Sharp) | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| System.Threading.Tasks.Extensions | 4.6.0 | .NET support library | MIT | © Microsoft Corporation | https://github.com/dotnet/runtime |
| `Assets/Resources/classdata.bytes` | — | Unity class/type-tree database read by AssetsTools.NET (`uncompressed.tpk`) | MIT | AssetRipper / ds5678 | https://github.com/AssetRipper/Tpk |

**Note on `classdata.bytes`:** this is `uncompressed.tpk` from the [AssetRipper/Tpk](https://github.com/AssetRipper/Tpk) `type_tree_tpk` workflow (`https://nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/uncompressed_file.zip`), renamed to `classdata.bytes` for Unity `Resources` loading. It describes Unity's own serialization formats and contains no *Cogs* data.

**Meta XR Core SDK** (`com.meta.xr.sdk.core` 201.0.0, from Meta's package registry; not stored in this
repository): the controller models (Quest 2, Quest 3/3S Touch Plus, Quest Pro Touch Pro, Quest) are
taken from it and drawn with *Cogs* textures from the player's own `Cogs_Data`. Copyright (c) Meta
Platforms, Inc. and affiliates. Used under the Oculus SDK License Agreement,
https://developers.meta.com/horizon/licenses/oculussdk/.

---

## MIT License (applies to every component above marked MIT, with its copyright line)

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The authoritative license text and exact copyright line for each project is the LICENSE file in its
repository, linked above.
