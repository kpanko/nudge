pluginManagement {
    repositories {
        google()
        mavenCentral()
        // Gradle's own home for plugins, as Android's template has
        // it: a second place to find a plugin if Maven Central fails
        // to answer the CI runner.
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "NudgeAndroid"
include(":app")
