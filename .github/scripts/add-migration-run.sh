#!/usr/bin/env bash
# add-migration-run.sh <Name>
#
# Adds the migration to each migrations project with `dotnet ef migrations add`, in the repository root, with the dotnet-ef
# version the projects reference (Microsoft.EntityFrameworkCore.Design, which Renovate moves) and a placeholder connection
# string: `migrations add` opens no database. Needs the .NET SDK.
set -euo pipefail

name=${1:?usage: add-migration-run.sh <Name>}
[[ "$name" =~ ^[A-Z][A-Za-z0-9]*$ ]] || { echo "::error::bad migration name: $name" >&2; exit 1; }

# One version, the same in the three projects: a mix would make each project's files with another tool
versions=""
for provider in SqlServer Postgres Sqlite; do
  project="GrifballWebApp.Migrations.$provider"
  v=$(sed -n 's/.*Include="Microsoft\.EntityFrameworkCore\.Design" *Version="\([^"]*\)".*/\1/p' "$project/$project.csproj" | head -1)
  [[ -n "$v" ]] || { echo "::error::no Microsoft.EntityFrameworkCore.Design reference in $project/$project.csproj" >&2; exit 1; }
  versions+="$provider=$v "
  ef=${ef:-$v}
  [[ "$v" == "$ef" ]] || { echo "::error::the migrations projects reference different Microsoft.EntityFrameworkCore.Design versions (${versions% }): update them together first" >&2; exit 1; }
done

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
echo "== dotnet-ef $ef"
dotnet tool install --global dotnet-ef --version "$ef" > /dev/null
export PATH="$PATH:$HOME/.dotnet/tools"

declare -A connection=(
  [SqlServer]='Server=localhost;Database=design;User Id=sa;Password=x;Encrypt=False'
  [Postgres]='Host=localhost;Database=design;Username=x;Password=x'
  [Sqlite]='Data Source=design.db'
)
for provider in SqlServer Postgres Sqlite; do
  project="GrifballWebApp.Migrations.$provider"
  echo "== $provider: restore"
  # dotnet ef builds without restoring (NETSDK1004 without project.assets.json)
  dotnet restore "$project"
  echo "== $provider: add $name"
  ConnectionStrings__GrifballWebApp="${connection[$provider]}" \
    dotnet ef migrations add "$name" --project "$project" --startup-project "$project"
done
echo "== done"
