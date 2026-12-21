#!/usr/bin/env bash
# Builds and launches one of Xanadu's exes. With no target it asks which in
# this terminal; extra arguments go to the exe.
#
#   ./run.sh                      -> a menu
#   ./run.sh --release <target>   -> any target below built and run in Release (-r for short): optimised
#                                    code, so CPU timings (F3, Autopsy) read as players get them
#   ./run.sh game [args]          -> the game (--scene=songselect, --play, --demo, --shot=<png> …)
#   ./run.sh editor [args]        -> the game, straight into the level editor
#   ./run.sh animator [args]      -> the animator (--clip=name@seconds …)
#   ./run.sh shaders [args]       -> the shader tool: shipped effects, edited beside their preview (--open=<name> …)
#   ./run.sh level-editor [args]  -> the GPU level editor (sibling to shaders, plays the launcher)
#   ./run.sh showcase [args]      -> the UI showcase
#   ./run.sh graph <spec.json> --shot=<png> -> a chart drawn with the UI (Tools/Graph/README.md)
#   ./run.sh visual-tests [args]  -> the visual test browser (--visual-test=<slug> --visual-test-exit …)
#   ./run.sh devtools [args]      -> Atlas, Autopsy, Moves and Arch, one tab each; builds the projects Atlas reads first, then refreshes ~/.cache/xanadu/atlas.txt (the map as greppable text)
#   ./run.sh devtools atlas [args]    -> opens on ATLAS, a chart of what types touch what
#                                        (--focus=<type>, --compare=A,B, --sort=used, --dump=<type>)
#   ./run.sh devtools autopsy [args]  -> opens on AUTOPSY, each exe's last launch (--methods, --dump[=app])
#   ./run.sh devtools autopsy game|editor|animator|shaders [args]
#                                 -> runs that target with the CPU sampler on, then opens
#                                    AUTOPSY on METHODS once it closes
#   ./run.sh devtools deps            -> opens on DEPS, every built DLL by level from what it really loads
#   ./run.sh devtools deps --dump[=name] -> builds the solution, then prints the same as text (no window)
#   ./run.sh devtools launch game|editor|animator|shaders [args] -> runs it until loading settles, then prints
#                                        where every ms went from typing the command to a usable window
#   ./run.sh clean                -> deletes every build (artifacts/: all projects build there)
#   ./run.sh devtools arch            -> opens on ARCH, the architecture as it should be, drawn by hand on a board (Docs/architecture.xab)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"

# Debug unless asked: the JIT doesn't optimise Debug builds, so they run a few times slower.
configuration=Debug
# Every project builds into artifacts/bin|obj/<Project>/<config> (UseArtifactsOutput in Directory.Build.props).
artifacts="$root/artifacts"
targets=(game editor level-editor animator shaders showcase graph visual-tests devtools)

# Started without a terminal and no target (a double click in the file manager): the
# menu would have nowhere to ask, so open one and run there. With a target given (a
# script, an agent) it runs here, so its output and exit code come back to the caller
# and a failure never leaves a window waiting for Enter.
if [[ $# -eq 0 && ! -t 0 && -z "${XANADU_RUN_WINDOW:-}" ]]; then
    for terminal in konsole kgx gnome-terminal xterm; do
        command -v "$terminal" >/dev/null || continue
        case "$terminal" in
            gnome-terminal | kgx) exec "$terminal" -- env XANADU_RUN_WINDOW=1 "$0" "$@" ;;
            *) exec "$terminal" -e env XANADU_RUN_WINDOW=1 "$0" "$@" ;;
        esac
    done
fi

# In a window of its own, a failed build or launch stays readable until Enter.
if [[ -n "${XANADU_RUN_WINDOW:-}" ]]; then
    trap 'status=$?; if [[ $status -ne 0 ]]; then echo; read -rp "Failed ($status). Press Enter to close. "; fi' EXIT
fi

# Returns empty when no source or build input in the repo is newer than $1.
sources_newer_than() {
    find "$root" -mindepth 1 \
        \( -path "$root/.git" -o -path "$root/.claude" -o -path "$root/.tmp" -o -path "$root/Assets" -o -path "$root/Docs" -o -path "$root/Songs" -o -path "$artifacts" \) -prune \
        -o \( \( -type f \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' -o -name '*.targets' -o -name '*.c' -o -name '*.h' -o -name '*.slang' -o -name 'LineCap.txt' -o -name 'BannedSymbols*.txt' \) \) -o -type d \) \
        -newer "$1" -print -quit 2>/dev/null || true
}

# Launches a built apphost directly when no source or build input is newer than its DLL (~16 ms vs ~3 s MSBuild check).
launch_project() {
    local rel="$1" asm="$2"
    shift 2
    local out="$artifacts/bin/$asm/${configuration,,}"
    local dll="$out/$asm.dll"
    local exe="$out/$asm"
    if [[ -z "${XANADU_FORCE_BUILD:-}" && -x "$exe" && -f "$dll" ]]; then
        if [[ -z "$(sources_newer_than "$dll")" ]]; then
            "$exe" "$@"
            return
        fi
    fi
    dotnet run -c "$configuration" --project "$root/$rel" -- "$@"
}

# Launches a ReadyToRun-published apphost in Release (falls back to launch_project in Debug or with XANADU_NO_R2R=1).
launch_r2r_project() {
    local rel="$1" asm="$2"
    shift 2
    if [[ "$configuration" != Release || -n "${XANADU_NO_R2R:-}" ]]; then
        launch_project "$rel" "$asm" "$@"
        return
    fi
    local os arch rid
    case "$(uname -s)" in
        Linux) os=linux ;;
        Darwin) os=osx ;;
        MINGW* | MSYS* | CYGWIN*) os=win ;;
        *) launch_project "$rel" "$asm" "$@"; return ;;
    esac
    case "$(uname -m)" in
        x86_64 | amd64) arch=x64 ;;
        aarch64 | arm64) arch=arm64 ;;
        *) launch_project "$rel" "$asm" "$@"; return ;;
    esac
    rid="$os-$arch"
    local dir="$artifacts/r2r/$asm"
    local exe="$dir/$asm"
    local r2r="$dir/$asm.r2r.dll"
    local stamp="$dir/.r2r-stamp"
    if [[ -n "${XANADU_FORCE_BUILD:-}" || ! -x "$exe" || ! -f "$r2r" || ! -f "$stamp" || -n "$(sources_newer_than "$stamp")" ]]; then
        rm -rf "$artifacts/obj/$asm/${configuration,,}_$rid/R2R" "$dir"
        dotnet publish -c "$configuration" -r "$rid" --no-self-contained -p:PublishReadyToRun=true -p:PublishReadyToRunComposite=true -o "$dir" "$root/$rel" -nologo -v minimal
        touch "$stamp"
    fi
    "$exe" "$@"
}

run() {
    # When launch was started: the launch breakdown counts the build check and process start from here.
    export XANADU_LAUNCHED_AT="$(date +%s%N)"
    local target="$1"
    shift
    case "$target" in
        game) launch_project Game/Host Xanadu.Host "$@" ;;
        editor) launch_project Game/Host Xanadu.Host --editor "$@" ;;
        animator) launch_project Tools/Animator Xanadu.AnimatorTool "$@" ;;
        shaders) launch_r2r_project Tools/Shaders Xanadu.ShaderTool "$@" ;;
        level-editor) launch_project Tools/LevelEditor Xanadu.LevelEditor "$@" ;;
        showcase) launch_project UI/Showcase Xanadu.Ui.Showcase "$@" ;;
        graph) launch_project Tools/Graph Xanadu.Graph "$@" ;;
        visual-tests) launch_project Tests/VisualTests Xanadu.VisualTests "$@" ;;
        clean)
            rm -rf "$artifacts"
            echo "Deleted every build ($artifacts)"
            ;;
        devtools)
            if [[ $# -gt 1 && "$1" == launch && " game editor animator shaders showcase visual-tests " == *" $2 "* ]]; then
                local launched="$2"
                shift 2
                # Runs the exe until its loading settles, then it quits itself and the breakdown prints.
                XANADU_LAUNCH_EXIT=1 run "$launched" "$@" || true
                launch_project Tools/DevTools Xanadu.DevTools launch --dump
                return
            fi
            if [[ $# -gt 1 && "$1" == autopsy && " game editor animator shaders " == *" $2 "* ]]; then
                local profiled="$2"
                shift 2
                # The exe's own exit code doesn't stop the autopsy: a crash is worth looking at too.
                XANADU_PROFILE=1 run "$profiled" "$@" || true
                launch_project Tools/DevTools Xanadu.DevTools autopsy --methods
                return
            fi
            if [[ $# -gt 1 && "$1" == deps && "$2" == --dump* ]]; then
                dotnet build -c "$configuration" "$root/Xanadu.sln" -v q -nologo >/dev/null 2>&1 || echo "devtools: the solution didn't fully build; failed projects show their last build" >&2
                dotnet run -c "$configuration" --project "$root/Tools/DevTools" --no-build -- "$@"
                return
            fi
            # Atlas reads its chart from the builds; a project that fails to build shows its last good one.
            local projects=(Game/Xanadu.csproj Tools/Animator Tools/Shaders Tools/DevTools UI/Showcase)
            local i=0 started=$SECONDS
            for project in "${projects[@]}"; do
                i=$((i + 1))
                echo "devtools: building $project for Atlas ($i/${#projects[@]})..." >&2
                dotnet build -c "$configuration" "$root/$project" -v q -nologo >/dev/null 2>&1 || echo "devtools: $project didn't build; Atlas shows its last build" >&2
            done
            echo "devtools: builds done in $((SECONDS - started))s, launching" >&2
            # The whole map as greppable text, for reading outside the window (agents too); out of the repo, refreshed alongside.
            local atlas="${XDG_CACHE_HOME:-$HOME/.cache}/xanadu/atlas.txt"
            mkdir -p "$(dirname "$atlas")"
            (dotnet run -c "$configuration" --project "$root/Tools/DevTools" --no-build -- atlas --dump-all="$atlas" >/dev/null 2>&1 &)
            dotnet run -c "$configuration" --project "$root/Tools/DevTools" -- "$@"
            ;;
        *)
            echo "Unknown target '$target' (choose from: ${targets[*]})" >&2
            return 1
            ;;
    esac
}

if [[ "${1:-}" == --release || "${1:-}" == -r ]]; then
    configuration=Release
    shift
fi

target="${1:-}"
[[ $# -gt 0 ]] && shift

# The menu: ↑/↓ (or k/j) move, Enter picks, a number picks at once, q or Esc quits.
choose() {
    local count=${#targets[@]} at=0 key rest i
    echo "Xanadu: which one?  ↑/↓ move · Enter runs · q quits" >&2
    tput civis >&2 2>/dev/null || true
    trap 'tput cnorm >&2 2>/dev/null || true' RETURN
    while true; do
        for ((i = 0; i < count; i++)); do
            if ((i == at)); then
                printf '\e[2K  \e[7m %d  %-14s\e[0m\n' "$((i + 1))" "${targets[i]}" >&2
            else
                printf '\e[2K   %d  %s\n' "$((i + 1))" "${targets[i]}" >&2
            fi
        done

        IFS= read -rsn1 key || return 1
        case "$key" in
            $'\e')
                rest=""
                IFS= read -rsn2 -t 0.05 rest || true
                case "$rest" in
                    '[A') at=$(((at + count - 1) % count)) ;;
                    '[B') at=$(((at + 1) % count)) ;;
                    '') return 1 ;;
                esac
                ;;
            k) at=$(((at + count - 1) % count)) ;;
            j) at=$(((at + 1) % count)) ;;
            q) return 1 ;;
            '') break ;;
            [1-9])
                if ((key <= count)); then
                    at=$((key - 1))
                    break
                fi
                ;;
        esac
        printf '\e[%dA' "$count" >&2
    done

    target="${targets[at]}"
}

if [[ -z "$target" ]]; then
    choose || exit 0
    echo "→ $target ($configuration)" >&2
fi

run "$target" "$@"
