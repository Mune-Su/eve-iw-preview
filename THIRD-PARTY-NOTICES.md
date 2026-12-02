# Third-party notices

## HISA

Source: <https://github.com/Crytopox/HISA>

A copy of the HISA map rendering source is vendored under
`src/AUTZ.IronWorks.Preview/ThirdParty/HISA/` from commit
`84a99dcc8d575498129a07d53be23d442e559d24` (HISA `main`, December 2026) and adapted to use this app's
Avalonia asset URI. HISA icons are copied to `src/AUTZ.IronWorks.Preview/Assets/Icons/`.

HISA's map data is also used: the 2D map positions of each system (from HISA's `eve-hk-sde.db`, built from
CCP's static data) and HISA's hand-made region layouts (from `solarSystemsStaticData.db`) are included under
`src/AUTZ.IronWorks.Preview/Data/`. Map V5.0 and V5.1 read them through HISA's map data service
(`ThirdParty/HISA/Hisa.MapData/`, adapted to drop HISA's live overlay services). MIT licence,
Copyright (c) 2026 Crytopox.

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

EVE Online, Fenris Creations/CCP Games, and related names and assets remain the
property of their respective owners. This project is unofficial and is not
affiliated with or endorsed by CCP Games.

