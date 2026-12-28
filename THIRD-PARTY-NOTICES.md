# Third-party notices

## HISA

Source: <https://github.com/Crytopox/HISA>

A copy of the HISA map rendering source is vendored under
`src/AUTZ.IronWorks.Preview/ThirdParty/HISA/` from commit
`84a99dcc8d575498129a07d53be23d442e559d24` (HISA `main`, December 2026) and adapted to use this app's
Avalonia asset URI. HISA icons are copied to `src/AUTZ.IronWorks.Preview/Assets/Icons/`.

HISA's map data is also used: the 2D map positions of each system (derived from HISA's `eve-hk-sde.db`,
built from CCP's static data) and HISA's hand-made region layouts (derived from
`solarSystemsStaticData.db`) are included as `src/AUTZ.IronWorks.Preview/Assets/Universe/hisa-map.json`.
MIT licence, Copyright (c) 2026 Crytopox.

HISA is licensed under the MIT License:

> Copyright (c) 2026 Crytopox
>
> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

The full upstream license and HISA's own notices are included in
`src/AUTZ.IronWorks.Preview/ThirdParty/HISA/LICENSE` and
`src/AUTZ.IronWorks.Preview/ThirdParty/HISA/THIRD-PARTY-NOTICES.md`.

## blue.Marshal reader/writer

Source: <https://github.com/TrueBrain/blue-marshal-rs>

`src/AUTZ.IronWorks.Preview/Services/BlueMarshal.cs` is a C# port of
TrueBrain's `blue-marshal-rs`, itself ported from CCP's `blue` `Marshal.cpp`.
It is used to read and rebuild character settings files selectively.

MIT License, Copyright (c) 2026 TrueBrain. Portions ported from
<https://github.com/carbonengine/blue/blob/release/2.x/src/Marshal.cpp>,
MIT License, Copyright (c) 2026 CCP Games.

> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

EVE Online, Fenris Creations/CCP Games, and related names and assets remain the
property of their respective owners. This project is unofficial and is not
affiliated with or endorsed by CCP Games.

