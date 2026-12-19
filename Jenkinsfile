node('master') {
    stage('Checkout') {
        deleteDir()
        checkout scm
        sh 'git submodule update --init --checkout peachpie'
    }

    def version = sh(script: 'bash ci/version.sh', returnStdout: true).trim()
    def compiler = sh(script: 'bash peachpie/ci/version.sh', returnStdout: true).trim()
    echo "Pinned PeachPie package version ${compiler}"
    currentBuild.displayName = "#${env.BUILD_NUMBER} ${version}"
    writeFile file: 'package-version.txt', text: version + '\n'
    stage('Install WordPress and Bedrock') {
        def composer = docker.image('composer:2')
        composer.pull()
        composer.inside('--entrypoint=') {
            sh 'COMPOSER_ALLOW_SUPERUSER=1 COMPOSER_HOME=/tmp/composer composer install --no-autoloader --ignore-platform-req=php --no-interaction --prefer-dist'
        }
    }
    def sdk = docker.image('mcr.microsoft.com/dotnet/sdk:11.0')
    sdk.pull()
    sdk.inside {
        withEnv(["HOME=/tmp/ci-home", "DOTNET_CLI_HOME=/tmp/ci-home",
                 "DOTNET_PROCESSOR_COUNT=4", "DOTNET_GCConserveMemory=7",
                 "PACKAGE_VERSION=${version}", "COMPILER_VERSION=${compiler}"]) {
            stage('Build, test and pack') {
                try {
                    sh 'bash ci/packages.sh "$PACKAGE_VERSION" "$COMPILER_VERSION"'
                } finally {
                    archiveArtifacts artifacts: 'artifacts/tests/*.trx', allowEmptyArchive: true
                }
                archiveArtifacts artifacts: 'artifacts/packages/PeachPied.WordPress*.nupkg,package-version.txt', fingerprint: true
            }

            if (env.BRANCH_NAME == 'dev' && !env.CHANGE_ID && !env.TAG_NAME) {
                stage('Publish private NuGet packages') {
                    withCredentials([string(credentialsId: 'EEVULNET_NUGET_TOKEN', variable: 'NUGET_TOKEN')]) {
                        sh '''
                            set +x
                            set -eu
                            for package in artifacts/packages/PeachPied.WordPress*.nupkg; do
                                test -s "$package"
                                dotnet nuget push "$package" --skip-duplicate \\
                                    --source https://packages.preagonal.net/nuget/ --api-key "$NUGET_TOKEN"
                            done
                        '''
                    }
                }
            }
        }
    }
}
