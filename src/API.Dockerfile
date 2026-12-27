FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
ARG BUILD_CONFIGURATION=Release

ENV TZ=Etc/UTC
ENV DOTNET_TieredPGO=1
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1

RUN echo "Target: $TARGETARCH" && echo "Build: $BUILDPLATFORM"

WORKDIR /src

COPY ["src/API/API.csproj", "API/"]
COPY ["src/HVO.Domain/HVO.Domain.csproj", "HVO.Domain/"]
COPY ["src/HVO.Fields/HVO.Fields.csproj", "HVO.Fields/"]
COPY ["src/HVO.Protocol/HVO.Protocol.csproj", "HVO.Protocol/"]

# Directory.Packages.props is in the repository root (build context is .)
COPY ["Directory.Packages.props", "./"]

RUN dotnet restore -a $TARGETARCH "API/API.csproj"

# Copy the rest of the src/ directory
COPY src/ .

WORKDIR "/src/API"
RUN dotnet build "API.csproj" -a $TARGETARCH -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "API.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "API.dll"]
