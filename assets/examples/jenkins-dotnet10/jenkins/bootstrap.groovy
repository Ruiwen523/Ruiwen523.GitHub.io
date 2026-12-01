import hudson.EnvVars
import hudson.model.Node
import hudson.model.User
import hudson.slaves.EnvironmentVariablesNodeProperty
import hudson.security.FullControlOnceLoggedInAuthorizationStrategy
import hudson.security.HudsonPrivateSecurityRealm
import hudson.slaves.DumbSlave
import hudson.slaves.JNLPLauncher
import hudson.slaves.RetentionStrategy
import jenkins.install.InstallState
import jenkins.model.Jenkins
import jenkins.model.JenkinsLocationConfiguration
import jenkins.security.ApiTokenProperty

// Trusted first-start script. Install only in this dedicated learning home.
def j = Jenkins.get()
def labRoot = new File(System.getenv('JENKINS_LAB_ROOT')).canonicalFile
def secrets = new File(labRoot, 'secrets')
def passwordFile = new File(secrets, 'admin-password.txt')
def password = passwordFile.getText('UTF-8').trim()
if (password.length() < 24) throw new IllegalStateException('Generate a private administrator password first')
def realm = new HudsonPrivateSecurityRealm(false, false, null)
if (User.getById('demo-admin', false) == null) realm.createAccount('demo-admin', password)
j.setSecurityRealm(realm)
def policy = new FullControlOnceLoggedInAuthorizationStrategy()
policy.setAllowAnonymousRead(false)
j.setAuthorizationStrategy(policy)
j.setNumExecutors(0)
j.setSlaveAgentPort(-1)
JenkinsLocationConfiguration.get().setUrl('http://127.0.0.1:8080/')
JenkinsLocationConfiguration.get().save()
def environment = j.globalNodeProperties.get(EnvironmentVariablesNodeProperty)
if (environment == null) {
    environment = new EnvironmentVariablesNodeProperty()
    j.globalNodeProperties.add(environment)
}
environment.envVars.put('JENKINS_LAB_ROOT', labRoot.absolutePath)
environment.envVars.put('DEMO_GIT_URL', 'git://127.0.0.1:9418/demo.git')
def agentRoot = new File(labRoot, 'agent').canonicalFile
agentRoot.mkdirs()
def node = j.getNode('windows-dotnet')
if (node == null) {
    node = new DumbSlave('windows-dotnet', agentRoot.absolutePath, new JNLPLauncher())
    node.setNodeDescription('Native Windows .NET 10 learning agent; same desktop user')
    node.setNumExecutors(1)
    node.setMode(Node.Mode.EXCLUSIVE)
    node.setLabelString('windows-dotnet')
    node.setRetentionStrategy(new RetentionStrategy.Always())
    j.addNode(node)
}
def quotePath = { File file -> '"' + file.absolutePath.replace('\\', '/') + '"' }
new File(secrets, 'agent.args').setText(
    '-jar\n' + quotePath(new File(agentRoot, 'agent.jar')) + '\n' +
    '-url\nhttp://127.0.0.1:8080/\n-secret\n' + node.toComputer().getJnlpMac() +
    '\n-name\nwindows-dotnet\n-webSocket\n-workDir\n' + quotePath(agentRoot) + '\n', 'UTF-8')
def user = User.getById('demo-admin', false)
def tokenFile = new File(secrets, 'api-token.txt')
if (!tokenFile.isFile()) {
    tokenFile.setText(user.getProperty(ApiTokenProperty).tokenStore.generateNewToken('local-lab-verifier').plainValue, 'UTF-8')
    user.save()
}
j.setInstallState(InstallState.INITIAL_SETUP_COMPLETED)
j.save()
println('Local learning controller configured with authentication and a dedicated agent; secrets remain in private files')
