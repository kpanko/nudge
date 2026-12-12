FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ src/
# The version and commit the app shows. The deploy job passes both;
# .git is not in the build context, so the build cannot find them.
ARG NUDGE_BUILD_NUMBER=0
ARG SOURCE_REVISION=
RUN dotnet publish src/Nudge.Web \
    --configuration Release \
    --output /app \
    -p:NudgeBuildNumber=$NUDGE_BUILD_NUMBER \
    -p:SourceRevisionId=$SOURCE_REVISION

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=litestream/litestream:0.3.13 \
    /usr/local/bin/litestream \
    /usr/local/bin/litestream
COPY litestream.yml /etc/litestream.yml
COPY run.sh /app/run.sh
COPY --from=build /app .
RUN chmod +x /app/run.sh && mkdir -p /data
ENV ASPNETCORE_HTTP_PORTS=8080
ENV ConnectionStrings__Nudge="Data Source=/data/nudge.db"
EXPOSE 8080
ENTRYPOINT ["/app/run.sh"]
