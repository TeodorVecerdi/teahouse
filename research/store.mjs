// Can many processes write one SQLite board at once on this machine, and how fast does another process see a post?
import { DatabaseSync } from 'node:sqlite'
import { spawn } from 'node:child_process'
import { mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
const [, self, role, file, id] = process.argv
const open = path => { const db = new DatabaseSync(path); db.exec('pragma journal_mode=wal; pragma busy_timeout=5000; pragma synchronous=normal'); return db }
if (role === 'write') {
  const db = open(file), add = db.prepare('insert into posts(who, body, at) values (?, ?, ?)')
  let worst = 0
  for (let i = 0; i < 500; i++) { const t = performance.now(); add.run(id, `post ${i} from ${id} about lanterns`, Date.now()); worst = Math.max(worst, performance.now() - t) }
  console.log(worst.toFixed(1))
} else {
  const path = join(mkdtempSync(join(tmpdir(), 'teahouse-')), 'board.db'), db = open(path)
  db.exec(`create table posts(id integer primary key, who text, body text, at integer);
    create virtual table words using fts5(body, content=posts, content_rowid=id, tokenize='unicode61 remove_diacritics 2');
    create trigger said after insert on posts begin insert into words(rowid, body) values (new.id, new.body); end`)
  const start = performance.now()
  const worst = await Promise.all(Array.from({ length: 16 }, (_, i) => new Promise(done => { let out = ''; const p = spawn(process.execPath, ['--no-warnings', self, 'write', path, `w${i}`]); p.stdout.on('data', d => out += d); p.stderr.on('data', d => out += d); p.on('close', () => done(out.trim())) })))
  const count = db.prepare('select count(*) n from posts').get().n
  console.log(`16 processes, 500 posts each: ${count} of 8000 kept in ${(performance.now() - start).toFixed(0)} ms, slowest single post ${Math.max(...worst.map(Number)).toFixed(0)} ms (${worst.some(w => isNaN(w)) ? 'ERRORS ' + worst.find(w => isNaN(w)).slice(0, 200) : 'no errors'})`)
  const version = db.prepare('pragma data_version'); let t = performance.now(); for (let i = 0; i < 10000; i++) version.get()
  console.log(`asking "is there anything new?": ${((performance.now() - t) / 10000 * 1000).toFixed(1)} microseconds`)
  db.exec("with recursive n(i) as (select 1 union all select i+1 from n where i<200000) insert into posts(who,body,at) select 'w', 'an old post number ' || i || ' on renderers and lanterns', i from n")
  t = performance.now(); const hits = db.prepare("select rowid from words where words match 'renderers AND 1234*' order by rank limit 5").all()
  console.log(`search in ${count + 200000} posts: ${(performance.now() - t).toFixed(1)} ms, ${hits.length} hits`)
}
