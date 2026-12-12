# shellcheck shell=bash
# Sourced by the scripts that run the installed tool. The tool's launcher looks for the .NET runtime in the default
# install location unless DOTNET_ROOT says otherwise: point it at the dotnet in use, for installs elsewhere (e.g.
# ~/.dotnet). Windows installs are in the default place.
case "$(uname -s)" in
  MINGW* | MSYS* | CYGWIN*) ;;
  *)
    if [ -z "${DOTNET_ROOT:-}" ]; then
      # Ask the SDK where its runtimes are: `dotnet` itself may be a symlink or a version manager's shim script.
      shared="$(dotnet --list-runtimes | sed -n 's/^Microsoft\.NETCore\.App [^ ]* \[\(.*\)\]$/\1/p' | head -1)"
      if [ -n "$shared" ]; then
        DOTNET_ROOT="$(dirname "$(dirname "$shared")")"
        export DOTNET_ROOT
      fi
    fi
    ;;
esac
