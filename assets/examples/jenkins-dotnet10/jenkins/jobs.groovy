import jenkins.model.Jenkins
import jenkins.branch.BranchSource
import jenkins.plugins.git.GitSCMSource
import jenkins.plugins.git.traits.BranchDiscoveryTrait
import jenkins.plugins.git.traits.TagDiscoveryTrait
import jenkins.branch.buildstrategies.basic.BranchBuildStrategyImpl
import jenkins.branch.buildstrategies.basic.TagBuildStrategyImpl
import com.cloudbees.hudson.plugins.folder.computed.PeriodicFolderTrigger
import org.jenkinsci.plugins.workflow.multibranch.WorkflowMultiBranchProject
import org.jenkinsci.plugins.workflow.multibranch.WorkflowBranchProjectFactory
import org.jenkinsci.plugins.workflow.job.WorkflowJob
import org.jenkinsci.plugins.workflow.cps.CpsFlowDefinition
import hudson.model.ParametersDefinitionProperty
import hudson.model.ChoiceParameterDefinition
import hudson.model.StringParameterDefinition
import hudson.model.BooleanParameterDefinition

// Trusted controller configuration; the Pipeline source itself stays in Git.
def j = Jenkins.get()
def labRoot = new File(System.getenv('JENKINS_LAB_ROOT')).canonicalFile
def project = j.getItem('demo-auto')
def created = project == null
if (project != null && !(project instanceof WorkflowMultiBranchProject)) throw new IllegalStateException('Unexpected demo-auto item')
project = project ?: j.createProject(WorkflowMultiBranchProject, 'demo-auto')
project.setDescription('Git discovery -> .NET 10 CI -> native Staging/Release deployment. No Docker.')
def source = new GitSCMSource('git://127.0.0.1:9418/demo.git')
source.setId('native-dotnet-demo-git-v1')
source.setTraits([new BranchDiscoveryTrait(), new TagDiscoveryTrait()])
def branchSource = new BranchSource(source)
branchSource.setBuildStrategies([new BranchBuildStrategyImpl(), new TagBuildStrategyImpl('', '')])
project.getSourcesList().replaceBy([branchSource])
def factory = new WorkflowBranchProjectFactory()
factory.setScriptPath('Jenkinsfile')
project.setProjectFactory(factory)
project.addTrigger(new PeriodicFolderTrigger('1m'))
project.save()

def manual = j.getItem('demo-manual')
if (manual != null && !(manual instanceof WorkflowJob)) throw new IllegalStateException('Unexpected demo-manual item')
manual = manual ?: j.createProject(WorkflowJob, 'demo-manual')
manual.setDescription('Build a fixed Git revision, review its version/SHA, then approve deploy or verified rollback.')
def definition = new File(labRoot, 'seed/Jenkinsfile.manual')
if (!definition.isFile()) throw new IllegalStateException('Copy the trusted manual definition to LabRoot/seed first')
manual.setDefinition(new CpsFlowDefinition(definition.getText('UTF-8'), true))
manual.removeProperty(ParametersDefinitionProperty)
manual.addProperty(new ParametersDefinitionProperty([
    new ChoiceParameterDefinition('ACTION', ['BUILD', 'DEPLOY', 'ROLLBACK'] as String[], 'Build, approved deploy, or approved rollback'),
    new StringParameterDefinition('SCM_REF', 'refs/tags/v1.0.0', 'Full allowed branch or version tag ref'),
    new ChoiceParameterDefinition('TARGET', ['Staging', 'Release'] as String[], 'Local demonstration environment'),
    new BooleanParameterDefinition('BAD_HEALTH_PROBE', false, 'Demonstrate failed health check and recovery')
]))
manual.save()
j.save()
if (created) project.scheduleBuild2(0)
println('Configured demo-auto: branch+tag discovery, regular+tag build strategies, periodic 1m indexing; demo-manual with parameters')
