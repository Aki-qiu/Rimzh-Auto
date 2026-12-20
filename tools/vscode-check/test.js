const vscode=require('vscode'),fs=require('fs'),path=require('path')
exports.run=async function(){
 const target=process.env.RIMZH_TEST_OUTPUT
 // Electron may strip empty strings inherited from the test runner.
 for(const i of (process.env.RIMZH_EMPTY_GIT_VALUES||'').split(',')){
  if(/^\d+$/.test(i)&&process.env['GIT_CONFIG_VALUE_'+i]===undefined)process.env['GIT_CONFIG_VALUE_'+i]=''
 }
 const proof={roots:vscode.workspace.workspaceFolders.map(w=>w.uri.fsPath)}
 const save=()=>fs.writeFileSync(target,JSON.stringify(proof,null,2))
 try{
  const ext=vscode.extensions.getExtension('vscode.git')
  const git=(await ext.activate()).getAPI(1)
  proof.binary=git.git.path
  for(let i=0;i<160&&git.repositories.length<proof.roots.length;i++)await new Promise(r=>setTimeout(r,250))
  proof.repositories=[]
  for(const repo of git.repositories){
   await repo.status()
   const log=await repo.log({maxEntries:5,all:true})
   const changes=repo.state.workingTreeChanges.concat(repo.state.untrackedChanges||[])
   const refs=await repo.getRefs({})
   const snapshots=[]
   for(const ref of refs.filter(r=>r.name?.startsWith('rimzh/'))){
    const entry=await repo.getCommit(ref.commit)
    snapshots.push({ref:ref.name,hash:entry.hash})
   }
   proof.repositories.push({root:repo.rootUri.fsPath,head:repo.state.HEAD?.commit,commits:log.map(x=>x.hash),refs:refs.map(x=>x.name),snapshots,changes:changes.length,staged:repo.state.indexChanges.length})
   save()
  }
  if(proof.roots.some(root=>!proof.repositories.find(r=>r.root.toLowerCase()===root.toLowerCase()&&r.head)))throw Error('VS Code did not open every folder')
  proof.ok=true
 }catch(e){proof.error=String(e.stack||e);throw e}
 finally{save()}
}
