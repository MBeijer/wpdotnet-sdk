def notify(status) {
    emailext (
        body: '$DEFAULT_CONTENT',
        recipientProviders: [
            [$class: 'CulpritsRecipientProvider'],
            [$class: 'DevelopersRecipientProvider'],
            [$class: 'RequesterRecipientProvider']
        ],
        replyTo: '$DEFAULT_REPLYTO',
        subject: '$DEFAULT_SUBJECT',
        to: '$DEFAULT_RECIPIENTS'
    )
}

@NonCPS
def killall_jobs() {
    def stopped = []
    def buildnum = env.BUILD_NUMBER.toInteger()
    def job = Jenkins.instance.getItemByFullName(env.JOB_NAME)
    for (build in job.builds) {
        if (build.isBuilding() && build.getNumber() < buildnum) {
            stopped.add("#" + build.getNumber())
            build.doStop()
        }
    }
    return stopped.join(', ')
}

def announce(String status, String description, String result) {
    def job = env.JOB_NAME.replace('%2F', '/')
    discordSend description: description, footer: "", link: env.BUILD_URL, result: result,
        title: "[${job}] ${status} #${env.BUILD_NUMBER}", webhookURL: env.GS2EMU_WEBHOOK
}

def buildStepDocker() {
    deleteDir()
    checkout scm
    sh 'test "$(git rev-parse HEAD)" = "$GIT_COMMIT"'
    sh 'git submodule update --init --checkout peachpie && git -C peachpie fetch --tags origin'
    def compiler = sh(script: 'bash peachpie/ci/version.sh release', returnStdout: true).trim()
    if (!compiler) {
        if (env.TAG_NAME || (!env.CHANGE_ID && (env.BRANCH_NAME in ['dev', 'main']))) {
            error('Publish the pinned PeachPie commit before releasing the SDK')
        }
        compiler = sh(script: 'bash peachpie/ci/version.sh', returnStdout: true).trim()
    }
    echo "Pinned PeachPie package version: ${compiler}"
    def tag = env.BRANCH_NAME == 'main' ? 'latest' : env.BRANCH_NAME.replaceAll(/[^a-zA-Z0-9_.-]/, '-')
    def EXTRA_VER = env.TAG_NAME ?: tag
    def VER = "/p:Version=${env.PACKAGE_VERSION}"
    def customImage

    stage("Building NuGet Package") {
        customImage = docker.build("eevul/wpdotnet-sdk:${EXTRA_VER}",
            "--platform linux/amd64 --build-arg BUILD_CONFIGURATION=Release --build-arg VER=${VER} --build-arg PEACHPIE_VERSION=${compiler} --load --pull -f Dockerfile .")
    }

    stage("Run tests...") {
        sh 'mkdir -p Testing artifacts'
        customImage.inside("-u 0") {
            try {
                sh '''
                    set -eu
                    cp /src/artifacts/packages/PeachPied.WordPress*.nupkg artifacts/
                    dotnet test /src/tests/Build.Plugin.Tests -c Release --no-build \\
                        --logger "trx;LogFileName=unit_tests.xml" --results-directory "$PWD/Testing"
                    dotnet test /src/tests/AspNetCore.Tests -c Release --no-build \\
                        --logger "trx;LogFileName=aspnetcore_tests.xml" --results-directory "$PWD/Testing"
                '''
            } finally {
                archiveArtifacts artifacts: 'Testing/**.xml', fingerprint: true, allowEmptyArchive: true
                stage("Xunit") {
                    xunit (
                        testTimeMargin: '3000',
                        thresholdMode: 1,
                        thresholds: [
                            skipped(failureThreshold: '0'),
                            failed(failureThreshold: '0')
                        ],
                        tools: [MSTest(
                            pattern: 'Testing/**.xml',
                            deleteOutputFiles: true,
                            failIfNotNew: false,
                            skipNoTestFiles: false,
                            stopProcessingIfError: true
                        )],
                        skipPublishingChecks: false
                    )
                }
            }
        }
        if (currentBuild.currentResult != 'SUCCESS') {
            error('Tests did not pass')
        }
        writeFile file: 'package-version.txt', text: env.PACKAGE_VERSION + '\n'
        archiveArtifacts artifacts: 'artifacts/*.nupkg,package-version.txt', fingerprint: true
    }

    if (env.TAG_NAME && !env.CHANGE_ID) {
        stage("Pushing NuGet") {
            customImage.inside("-u 0") {
                withCredentials([string(credentialsId: 'EEVULNET_NUGET_TOKEN', variable: 'NUGET_TOKEN')]) {
                    sh '''
                        set +x
                        set -eu
                        for package in /src/artifacts/packages/PeachPied.WordPress*."$TAG_NAME".nupkg; do
                            test -s "$package"
                            dotnet nuget push "$package" --skip-duplicate \\
                                -s https://packages.preagonal.net/nuget/ -k "$NUGET_TOKEN"
                        done
                    '''
                }
            }
            announce('Artifact Successful', 'NuGet Successful', 'SUCCESS')
        }
    }
}

def createReleaseTag(String tagName) {
    def iso8601Date = sh(script: 'date -Iseconds', returnStdout: true).trim()
    writeJSON file: 'release-tag.json', json: [
        tag: tagName, message: env.COMMIT_MSG, object: env.GIT_COMMIT, type: 'commit',
        tagger: [name: 'mbeijer-pipeline[bot]', email: '1080835+mbeijer-pipeline[bot]@users.noreply.github.com', date: iso8601Date]
    ]
    withCredentials([string(credentialsId: 'MBEIJER_GITHUB_TOKEN', variable: 'GITHUB_TOKEN')]) {
        sh '''
            set +x
            curl -fsSL -H 'Accept: application/vnd.github+json' -H "Authorization: Bearer $GITHUB_TOKEN" \\
                -H 'X-GitHub-Api-Version: 2022-11-28' --data-binary @release-tag.json \\
                https://api.github.com/repos/MBeijer/wpdotnet-sdk/git/tags -o tag-response.json
        '''
        def response = readJSON file: 'tag-response.json'
        writeJSON file: 'release-ref.json', json: [ref: "refs/tags/${tagName}", sha: response.sha]
        sh '''
            set +x
            curl -fsSL -H 'Accept: application/vnd.github+json' -H "Authorization: Bearer $GITHUB_TOKEN" \\
                -H 'X-GitHub-Api-Version: 2022-11-28' --data-binary @release-ref.json \\
                https://api.github.com/repos/MBeijer/wpdotnet-sdk/git/refs -o ref-response.json
        '''
    }
}

node('master') {
    def stopped = killall_jobs()
    if (stopped) {
        announce('Killing tasks', "Superseded ${stopped} in favor of #${env.BUILD_NUMBER}", 'ABORTED')
    }
    try {
        deleteDir()
        checkout scm
        env.GIT_COMMIT = sh(script: 'git rev-parse HEAD', returnStdout: true).trim()
        env.COMMIT_MSG = sh(script: 'git log -1 --pretty=%B', returnStdout: true).trim()
        sh 'git fetch --tags https://github.com/MBeijer/wpdotnet-sdk.git'
        env.LATEST_TAG = sh(script: 'bash ci/version.sh latest', returnStdout: true).trim()
        echo "Latest tag: ${env.LATEST_TAG}"
        def releaseBranch = !env.CHANGE_ID && !env.TAG_NAME && (env.BRANCH_NAME in ['main', 'dev'])
        if (env.TAG_NAME) {
            if (!(env.TAG_NAME ==~ /[0-9]+\.[0-9]+\.[0-9]+/)) {
                error('Only numeric release tags can publish packages')
            }
            sh 'test "$(bash ci/version.sh release)" = "$TAG_NAME"'
            env.PACKAGE_VERSION = env.TAG_NAME
            sh 'git tag -l --format="%(contents)" "$TAG_NAME" > RELEASE_DESCRIPTION.txt'
            archiveArtifacts artifacts: 'RELEASE_DESCRIPTION.txt'
        } else {
            env.PACKAGE_VERSION = sh(script: 'bash ci/version.sh', returnStdout: true).trim()
        }
        announce('Build Started', env.COMMIT_MSG, currentBuild.currentResult)
        node('amd64') {
            try {
                buildStepDocker()
            } finally {
                deleteDir()
            }
        }
        if (releaseBranch) {
            stage('Create GitHub tag') {
                def tagName = sh(script: 'bash ci/version.sh next "$BRANCH_NAME"', returnStdout: true).trim()
                if (tagName) {
                    createReleaseTag(tagName)
                } else {
                    echo 'This commit already has a release tag.'
                }
            }
        }
    } catch (org.jenkinsci.plugins.workflow.steps.FlowInterruptedException interrupted) {
        throw interrupted
    } catch (err) {
        currentBuild.result = 'FAILURE'
        announce('Build Failed', err.toString(), currentBuild.currentResult)
        notify('Build Failed')
        throw err
    } finally {
        deleteDir()
    }
}
