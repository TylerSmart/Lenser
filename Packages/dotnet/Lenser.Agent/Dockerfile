FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY Packages/dotnet/Lenser.Protocol/Lenser.Protocol.csproj Packages/dotnet/Lenser.Protocol/
COPY Packages/dotnet/Lenser.Agent/Lenser.Agent.csproj Packages/dotnet/Lenser.Agent/
RUN dotnet restore Packages/dotnet/Lenser.Agent/Lenser.Agent.csproj -a $TARGETARCH

COPY Packages/dotnet/Lenser.Protocol Packages/dotnet/Lenser.Protocol
COPY Packages/dotnet/Lenser.Agent Packages/dotnet/Lenser.Agent
WORKDIR /src/Packages/dotnet/Lenser.Agent
RUN dotnet publish -c Release -a $TARGETARCH --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ARG APP_VERSION=""
ENV APP_VERSION=${APP_VERSION}
ENTRYPOINT ["dotnet", "Lenser.Agent.dll"]
