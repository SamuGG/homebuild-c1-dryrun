# The diagnostic tools for a container that has no shell and no tools of its own: perf/tools.sh runs it beside the API.
FROM mcr.microsoft.com/dotnet/sdk:11.0
RUN for t in counters trace stack; do dotnet tool install "dotnet-$t" --version 11.0.756701 --tool-path /tools || exit 1; done
ENV PATH="/tools:${PATH}" DOTNET_CLI_HOME=/home/app
