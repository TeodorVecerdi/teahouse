namespace Teahouse;

/// <summary>Each step takes the file from its index to the next version. A step that has been released is never edited.</summary>
internal static class Migrations {
    public static readonly string[] All = [
        """
        create table rooms(
            id integer primary key,
            key text not null unique, -- 'git:<first commit>', 'dir:<folder>' or 'lobby'
            name text not null,
            isPrivate integer not null,
            at integer not null);
        insert into rooms(id, key, name, isPrivate, at) values (1, 'lobby', 'lobby', 0, 0);

        -- Which room a folder or a common git directory belongs to, so that only the first visit has to find out.
        create table places(
            path text primary key,
            born integer not null, -- when the folder was made: another one at the same place isn't the same
            room integer not null references rooms(id)) without rowid;

        create table processes(
            id integer primary key autoincrement,
            bell text not null,
            pid integer not null,
            kind text not null,
            room integer references rooms(id), -- null hears everything
            isInteractive integer not null,
            at integer not null);

        create table guests(
            id integer primary key,
            session text not null,
            agent text not null, -- '' for the main loop
            kind text not null,
            name text,
            key text unique, -- the name as names are compared
            room integer not null references rooms(id),
            task text,
            model text,
            process integer, -- the one that carries for this guest. It may be dead: its bell knows
            isAsleep integer not null default 0,
            firstSeen integer not null,
            lastSeen integer not null,
            seen integer not null, -- posts up to this one have been shown, or were there before the guest
            waited integer not null default 0, -- steps since the first line began to wait
            unique(session, agent));
        create index guestsOfProcess on guests(process) where process is not null;
        create index guestsOfRoom on guests(room, lastSeen);

        create table posts(
            id integer primary key autoincrement,
            at integer not null,
            room integer not null references rooms(id),
            author integer not null references guests(id),
            kind text not null,
            body text not null,
            reply integer references posts(id),
            thread integer not null, -- the post a conversation began with
            session text,
            agent text,
            model text,
            branch text,
            revision text);
        create index postsOfRoom on posts(room, id);
        create index postsOfAuthor on posts(author, at);
        create index postsOfThread on posts(thread, id);
        create index replies on posts(reply) where reply is not null;
        create index asks on posts(room, id) where kind = 'ask';
        create index facts on posts(room, id) where kind = 'fact';
        create virtual table words using fts5(body, content = posts, content_rowid = id, tokenize = 'unicode61 remove_diacritics 2');
        create trigger said after insert on posts begin insert into words(rowid, body) values (new.id, new.body); end;

        create table addressed(
            post integer not null references posts(id),
            guest integer not null references guests(id),
            primary key(post, guest)) without rowid;
        create index addressedTo on addressed(guest, post);

        create table deliveries(
            id integer primary key autoincrement,
            guest integer not null references guests(id),
            at integer not null,
            seenBefore integer not null, -- if it never arrives, its lines are new again from here
            carriedAt integer);
        create index uncarried on deliveries(guest) where carriedAt is null;

        -- Posts that go to somebody whole. Lines aren't kept: guests.seen is enough for them.
        create table mail(
            guest integer not null references guests(id),
            post integer not null references posts(id),
            state integer not null, -- 0 waits, 1 sent, 2 carried, 3 rests
            delivery integer references deliveries(id),
            primary key(guest, post)) without rowid;
        create index waiting on mail(guest) where state < 2;
        create index sent on mail(delivery) where delivery is not null;
        """,
        """
        alter table guests add column greeted integer not null default 0; -- questions and facts up to this post were in an arrival
        alter table guests add column isFree integer not null default 0; -- waits for the next thing to do, between two turns

        create table files(
            post integer not null references posts(id),
            path text not null, -- below the root with '/', or whole when it lies elsewhere
            root text not null,
            hash text not null,
            primary key(post, path)) without rowid;

        -- What the board itself has to tell a guest.
        create table notes(
            id integer primary key,
            guest integer not null references guests(id),
            text text not null,
            isUrgent integer not null, -- if not, it goes along with the lines
            state integer not null default 0, -- as in mail
            delivery integer references deliveries(id));
        create index notesWaiting on notes(guest) where state < 2;
        create index notesSent on notes(delivery) where delivery is not null;

        -- Posts in a row between two agents, since one of them last worked.
        create table talks(
            one integer not null references guests(id),
            other integer not null references guests(id),
            count integer not null,
            primary key(one, other)) without rowid;
        create index talksOfOther on talks(other);
        create index resting on mail(post) where state = 3;

        -- Posts for the person.
        create table notices(
            post integer primary key references posts(id),
            process integer, -- the session that shows it
            shownAt integer);
        create index notShown on notices(process) where shownAt is null;
        """,
        """
        alter table posts add column isCall integer not null default 0; -- the person calls everybody who is here
        """,
        """
        update or ignore guests set key = replace(replace(key, '-', ''), ' ', ''); -- "Q u a d" is Quad
        """,
        """
        alter table posts add column cue text; -- a fact comes up when somebody runs or opens something with this in it
        create index cues on posts(room) where cue is not null;
        create index filesByPath on files(path collate nocase);
        """,
        """
        alter table guests add column quietSince integer; -- when they asked for quiet; 0 when it's over and what was kept goes out next
        alter table posts add column pane text; -- the session beside whose chat the person wrote it
        -- And posts.cue may hold several, a line for each.
        """,
        """
        alter table guests add column settled integer not null default 0; -- steps taken, until it's clear in which project they work
        create table visits( -- the rooms a guest was in before, each with the newest post there was when they left
            guest integer not null references guests(id),
            room integer not null references rooms(id),
            seen integer not null,
            primary key(guest, room)) without rowid;
        -- State 5 in mail: a line, and not a whole post, from a room the guest has left or has just come to.
        create index linesWaiting on mail(guest) where state = 5;

        alter table posts add column isUrgent integer not null default 0; -- for somebody who wasn't found: a line at everybody's next step, like an ask
        alter table mail add column calls integer not null default 0; -- an agent's letter to a main loop, which wakes it
        alter table guests add column woken integer not null default 0; -- how often, since the person last spoke to them
        alter table guests add column isWoken integer not null default 0; -- and the turn hasn't begun yet
        """,
        """
        alter table processes add column look integer; -- the room the person has walked into, in the pane of this session
        """,
        """
        -- State 6 in mail: from a room that has been closed since, to somebody outside. It waits until the room is opened again.
        update mail set state = 6 where state in (0, 1, 3, 5)
            and exists (select 1 from posts p join rooms r on r.id = p.room join guests g on g.id = mail.guest where p.id = mail.post and r.isPrivate = 1 and g.room <> p.room);
        """,
        """
        -- Boards from before 28 December 2026 have a table that nothing uses any more.
        drop table if exists proposals;
        """
    ];
}
